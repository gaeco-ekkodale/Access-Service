// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.Access.Infrastructure.Repositories;

/// <summary>
/// The rules worked out set-based in SQL: IFC alone has about 241,000 class properties, so neither the
/// expansion into rows nor the derivation of rules from rows goes row by row.
/// </summary>
/// <remarks>
/// Rights are stored as numbers: 0 None, 1 Write, 2 Read. A class without a parent in its guideline is
/// a root; without a rule on it or above it, a class takes the rule of its guideline, if there is one,
/// else None. Identifiers are compared, grouped and sorted in
/// byte order (COLLATE "C"): the database collation handles 241,000 long identifiers several times slower.
/// The rows of the pair are read once, before the join, so no join looks them up per property.
/// </remarks>
public static class AccessRuleSql
{
    /// <summary>The deepest class tree followed; deeper classes, and classes in a parent cycle, take their own rule, the guideline's or None.</summary>
    public const int MaxDepth = 200;

    /// <summary>
    /// Creates the temporary table <c>rule_rows</c>: per class property of every guideline the use case
    /// <c>@use_case</c> and user group <c>@user_group</c> have a rule or a row on, the right the nearest
    /// rule gives it (<c>r</c>), its name, and the row it has now (<c>right_id</c>, <c>saved</c>, <c>saved_name</c>).
    /// A class held by several guidelines takes the rules of the one with the smallest id.
    /// </summary>
    public static readonly string ExpandIntoRuleRows = $"""
        CREATE TEMP TABLE rule_rows ON COMMIT DROP AS
        WITH RECURSIVE rules AS MATERIALIZED (
            SELECT guideline_id, kind, classification_identifier COLLATE "C" AS cid,
                property_identifier COLLATE "C" AS pid, "right"
            FROM access_rule
            WHERE use_case_id = @use_case AND user_group_id = @user_group
        ), scope AS MATERIALIZED (
            SELECT guideline_id FROM access_rule WHERE use_case_id = @use_case AND user_group_id = @user_group
            UNION
            SELECT c.guideline_id
            FROM accessright a
            JOIN guideline_classification c ON c.identifier = a.guideline_classification_id COLLATE "C"
            WHERE a.usecase_id = @use_case AND a.usergroup_id = @user_group
        ), cls AS MATERIALIZED (
            SELECT c.guideline_id, c.identifier AS cid, c.parent COLLATE "C" AS parent
            FROM guideline_classification c
            WHERE c.guideline_id IN (SELECT guideline_id FROM scope)
        ), tree AS (
            SELECT c.guideline_id, c.cid, coalesce(cr."right", gr."right", 0) AS eff, 1 AS depth
            FROM cls c
            LEFT JOIN rules gr ON gr.kind = 0 AND gr.guideline_id = c.guideline_id
            LEFT JOIN rules cr ON cr.kind = 1 AND cr.guideline_id = c.guideline_id AND cr.cid = c.cid
            WHERE c.parent IS NULL OR NOT EXISTS (SELECT 1 FROM cls p WHERE p.guideline_id = c.guideline_id AND p.cid = c.parent)
            UNION ALL
            SELECT c.guideline_id, c.cid, coalesce(cr."right", t.eff), t.depth + 1
            FROM tree t
            JOIN cls c ON c.guideline_id = t.guideline_id AND c.parent = t.cid
            LEFT JOIN rules cr ON cr.kind = 1 AND cr.guideline_id = c.guideline_id AND cr.cid = c.cid
            WHERE t.depth < {MaxDepth}
        ), eff AS MATERIALIZED (
            SELECT c.guideline_id, c.cid, coalesce(t.eff, cr."right", gr."right", 0) AS eff
            FROM cls c
            LEFT JOIN tree t ON t.guideline_id = c.guideline_id AND t.cid = c.cid
            LEFT JOIN rules gr ON gr.kind = 0 AND gr.guideline_id = c.guideline_id
            LEFT JOIN rules cr ON cr.kind = 1 AND cr.guideline_id = c.guideline_id AND cr.cid = c.cid
        ), props AS (
            SELECT cp.guideline_id, cp.classification_identifier AS cid, cp.property_identifier AS pid
            FROM guideline_classification_property cp
            WHERE cp.guideline_id IN (SELECT guideline_id FROM scope)
              AND cp.property_identifier IS NOT NULL
            GROUP BY 1, 2, 3
        ), desired AS (
            SELECT DISTINCT ON (p.cid, p.pid) p.guideline_id, p.cid, p.pid, coalesce(pr."right", e.eff) AS r
            FROM props p
            JOIN eff e ON e.guideline_id = p.guideline_id AND e.cid = p.cid
            LEFT JOIN rules pr ON pr.kind = 2 AND pr.guideline_id = p.guideline_id AND pr.cid = p.cid AND pr.pid = p.pid
            ORDER BY p.cid, p.pid, p.guideline_id
        ), names AS MATERIALIZED (
            SELECT gp.guideline_id, gp.identifier AS pid, gp.name
            FROM guideline_property gp
            WHERE gp.guideline_id IN (SELECT guideline_id FROM scope)
        ), saved AS MATERIALIZED (
            SELECT a.id, a.guideline_classification_id COLLATE "C" AS cid, a.guidline_classification_property_id COLLATE "C" AS pid,
                a."right", a.name
            FROM accessright a
            WHERE a.usecase_id = @use_case AND a.usergroup_id = @user_group
        )
        SELECT d.cid, d.pid, d.r, left(coalesce(nullif(n.name, ''), d.pid), 150) AS name,
            a.id AS right_id, a."right" AS saved, a.name AS saved_name
        FROM desired d
        LEFT JOIN names n ON n.guideline_id = d.guideline_id AND n.pid = d.pid
        LEFT JOIN saved a ON a.cid = d.cid AND a.pid = d.pid;
        ANALYZE rule_rows;
        """;

    /// <summary>Brings the rows of <c>@use_case</c> and <c>@user_group</c> to <c>rule_rows</c>: updates, deletes and inserts, in that order.</summary>
    public const string UpdateRows = """
        UPDATE accessright a SET "right" = s.r, name = s.name
        FROM rule_rows s
        WHERE a.id = s.right_id AND s.r <> 0 AND (s.saved <> s.r OR s.saved_name <> s.name)
        """;

    /// <inheritdoc cref="UpdateRows"/>
    public const string DeleteRows = """
        DELETE FROM accessright a
        USING rule_rows s
        WHERE a.id = s.right_id AND s.r = 0
        """;

    /// <inheritdoc cref="UpdateRows"/>
    public const string InsertRows = """
        INSERT INTO accessright (id, name, guideline_classification_id, usergroup_id, usecase_id, guidline_classification_property_id, "right")
        SELECT gen_random_uuid()::text, s.name, s.cid, @user_group, @use_case, s.pid, s.r
        FROM rule_rows s
        WHERE s.right_id IS NULL AND s.r <> 0 AND length(s.cid) <= 300 AND length(s.pid) <= 300
        """;

    /// <summary>
    /// Derives rules from the rights in the table <c>rule_source</c> (<c>u</c> use case, <c>g</c> user
    /// group, <c>cid</c> class, <c>pid</c> property, <c>r</c> right; identifiers in byte order), so that
    /// expanding them gives the same rights on every class property the guideline projection holds: a
    /// class rule where the right most of a class's properties have differs from what it inherits (None at
    /// the top); a property rule where a property differs from its class. Rights on properties no guideline
    /// holds give no rule. Inserts into <c>access_rule</c>, keeping rules there.
    /// </summary>
    public static readonly string DeriveFromRuleSource = $"""
        CREATE TEMP TABLE derive_props ON COMMIT DROP AS
        WITH cp AS (
            SELECT guideline_id AS gl, classification_identifier AS cid, property_identifier AS pid
            FROM guideline_classification_property
            WHERE property_identifier IS NOT NULL
            GROUP BY 1, 2, 3
        ), pairs AS (
            SELECT DISTINCT u, g FROM rule_source
        ), granted AS (
            SELECT u, g, cid, pid, CASE WHEN bool_or(r = 1) THEN 1 WHEN bool_or(r = 2) THEN 2 ELSE 0 END AS r
            FROM rule_source
            WHERE r <> 0
            GROUP BY 1, 2, 3, 4
        )
        SELECT p.u, p.g, cp.gl, cp.cid, cp.pid, coalesce(s.r, 0) AS r
        FROM pairs p
        CROSS JOIN cp
        LEFT JOIN granted s ON s.u = p.u AND s.g = p.g AND s.cid = cp.cid AND s.pid = cp.pid;
        ANALYZE derive_props;

        CREATE TEMP TABLE derive_own ON COMMIT DROP AS
        SELECT u, g, gl, cid, (array_agg(r ORDER BY n DESC, r))[1] AS own
        FROM (SELECT u, g, gl, cid, r, count(*) AS n FROM derive_props GROUP BY 1, 2, 3, 4, 5) x
        GROUP BY 1, 2, 3, 4;

        CREATE TEMP TABLE derive_tree ON COMMIT DROP AS
        WITH RECURSIVE pairs AS (
            SELECT DISTINCT u, g FROM rule_source
        ), cls AS MATERIALIZED (
            SELECT guideline_id AS gl, identifier AS cid, parent COLLATE "C" AS parent FROM guideline_classification
        ), tree AS (
            SELECT p.u, p.g, c.gl, c.cid, coalesce(o.own, 0) AS eff, 0 AS inherited, o.own, 1 AS depth
            FROM pairs p
            CROSS JOIN cls c
            LEFT JOIN derive_own o ON o.u = p.u AND o.g = p.g AND o.gl = c.gl AND o.cid = c.cid
            WHERE c.parent IS NULL OR NOT EXISTS (SELECT 1 FROM cls pc WHERE pc.gl = c.gl AND pc.cid = c.parent)
            UNION ALL
            SELECT t.u, t.g, c.gl, c.cid, coalesce(o.own, t.eff), t.eff, o.own, t.depth + 1
            FROM tree t
            JOIN cls c ON c.gl = t.gl AND c.parent = t.cid
            LEFT JOIN derive_own o ON o.u = t.u AND o.g = t.g AND o.gl = c.gl AND o.cid = c.cid
            WHERE t.depth < {MaxDepth}
        )
        SELECT u, g, gl, cid, eff, inherited, own FROM tree;

        INSERT INTO derive_tree
        SELECT p.u, p.g, c.guideline_id, c.identifier, coalesce(o.own, 0), 0, o.own
        FROM (SELECT DISTINCT u, g FROM rule_source) p
        CROSS JOIN guideline_classification c
        LEFT JOIN derive_own o ON o.u = p.u AND o.g = p.g AND o.gl = c.guideline_id AND o.cid = c.identifier
        WHERE NOT EXISTS (
            SELECT 1 FROM derive_tree t
            WHERE t.u = p.u AND t.g = p.g AND t.gl = c.guideline_id AND t.cid = c.identifier);
        ANALYZE derive_tree;

        INSERT INTO access_rule (use_case_id, user_group_id, guideline_id, kind, classification_identifier, property_identifier, "right")
        SELECT u, g, gl, 1, cid, '', own
        FROM derive_tree
        WHERE own IS NOT NULL AND own <> inherited
        UNION ALL
        SELECT p.u, p.g, p.gl, 2, p.cid, p.pid, p.r
        FROM derive_props p
        JOIN derive_tree t ON t.u = p.u AND t.g = p.g AND t.gl = p.gl AND t.cid = p.cid
        WHERE p.r <> t.eff
        ON CONFLICT DO NOTHING;
        """;
}
