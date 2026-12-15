// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Domain.Models;
using Gaeco.Access.Domain.Models.Enums;
using Gaeco.Access.Domain.Repositories;
using Gaeco.Guideline.Projection.Entities;
using Gaeco.UseCase.Projection.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gaeco.Access.Infrastructure.Repositories;

/// <summary>The rules of the user groups per use case, kept in <c>access_rule</c> and expanded in SQL.</summary>
public sealed class AccessRulesRepository : IAccessRulesRepository
{
    /// <summary>The longest an expansion or derivation may run; IFC as a whole takes seconds.</summary>
    private static readonly TimeSpan BulkCommandTimeout = TimeSpan.FromMinutes(5);

    private readonly AccessRightDbContext _context;

    /// <summary>Initializes a new instance of the <see cref="AccessRulesRepository"/> class.</summary>
    /// <param name="context">The database context.</param>
    public AccessRulesRepository(AccessRightDbContext context)
    {
        _context = context;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AccessRuleState>> GetRulesAsync(Guid useCaseId, Guid? userGroupId, CancellationToken cancellationToken = default)
    {
        var classes = _context.Set<ProjectedClassification>();
        var properties = _context.Set<ProjectedClassificationProperty>();
        var rules = _context.AccessRules.AsNoTracking().Where(r => r.UseCaseId == useCaseId);
        if (userGroupId is { } groupId)
            rules = rules.Where(r => r.UserGroupId == groupId);

        var rows = await rules
            .Select(r => new
            {
                Rule = r,
                Held = r.Kind == AccessRuleKind.Guideline
                    ? classes.Any(c => c.GuidelineId == r.GuidelineId)
                    : r.Kind == AccessRuleKind.Class
                    ? classes.Any(c => c.GuidelineId == r.GuidelineId && c.Identifier == r.ClassificationIdentifier)
                    : properties.Any(p => p.GuidelineId == r.GuidelineId && p.ClassificationIdentifier == r.ClassificationIdentifier && p.PropertyIdentifier == r.PropertyIdentifier),
            })
            .ToListAsync(cancellationToken);

        return rows
            .Select(row => new AccessRuleState(row.Rule.UserGroupId, row.Rule.Target, row.Rule.Right, !row.Held))
            .OrderBy(r => r.UserGroupId)
            .ThenBy(r => r.Target.GuidelineId)
            .ThenBy(r => r.Target.ClassificationIdentifier, StringComparer.Ordinal)
            .ThenBy(r => r.Target.PropertyIdentifier, StringComparer.Ordinal)
            .ToList();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>> GetUseCasesWithRulesAsync(IReadOnlyCollection<string>? userGroupPaths, CancellationToken cancellationToken = default)
    {
        var groups = _context.UserGroups.Where(g => g.MissingSince == null);
        if (userGroupPaths is not null)
            groups = groups.Where(g => userGroupPaths.Contains(g.Path));

        var rules = _context.AccessRules;
        return await _context.Set<ProjectedUseCase>()
            .Where(u => rules.Any(r => r.UseCaseId == u.UseCaseId && groups.Any(g => g.Id == r.UserGroupId)))
            .Select(u => u.UseCaseId)
            .OrderBy(id => id)
            .ToListAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<AccessRuleCommitResult> ApplyAsync(
        Guid useCaseId, Guid userGroupId, IReadOnlyCollection<AccessRuleChange> changes, bool removeOthers, CancellationToken cancellationToken = default)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
        // A save racing the deletion can still commit; the cleanup removes its rules then.
        if (await _context.UseCaseCleanups.AnyAsync(c => c.UseCaseId == useCaseId && c.Deleted, cancellationToken))
            throw new UseCaseDeletedException(useCaseId);
        var existing = await _context.AccessRules
            .Where(r => r.UseCaseId == useCaseId && r.UserGroupId == userGroupId)
            .ToListAsync(cancellationToken);
        var byTarget = existing.ToDictionary(r => r.Target);
        var before = CountRules(existing);

        int added = 0, changed = 0, removed = 0;
        foreach (var change in changes)
        {
            byTarget.TryGetValue(change.Target, out var rule);
            if (change.Right is not { } right)
            {
                if (rule is null)
                    continue;
                _context.AccessRules.Remove(rule);
                byTarget.Remove(change.Target);
                removed++;
            }
            else if (rule is null)
            {
                rule = new AccessRule(useCaseId, userGroupId, change.Target, right);
                _context.AccessRules.Add(rule);
                byTarget[change.Target] = rule;
                added++;
            }
            else if (rule.Right != right)
            {
                rule.Right = right;
                changed++;
            }
        }

        if (removeOthers)
        {
            var named = changes.Select(c => c.Target).ToHashSet();
            foreach (var rule in existing.Where(r => !named.Contains(r.Target)))
            {
                _context.AccessRules.Remove(rule);
                byTarget.Remove(rule.Target);
                removed++;
            }
        }

        CheckLimits(before, CountRules(byTarget.Values));
        if (added + changed + removed > 0)
            _context.RightsPublicationRequests.Add(new RightsPublicationRequest(useCaseId, userGroupId));

        await _context.SaveChangesAsync(cancellationToken);
        if (byTarget.Count == 0 && (removed > 0 || removeOthers))
            await RemoveRowsWithoutRulesAsync(useCaseId, userGroupId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new AccessRuleCommitResult(added, changed, removed);
    }

    /// <inheritdoc />
    public async Task<(int Rules, int Skipped)> ImportRightsAsync(
        Guid useCaseId, Guid userGroupId, IReadOnlyCollection<AccessRightChange> rights, bool merge, CancellationToken cancellationToken = default)
    {
        using var timeout = BulkTimeout();
        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
        var before = CountRules(await _context.AccessRules.AsNoTracking()
            .Where(r => r.UseCaseId == useCaseId && r.UserGroupId == userGroupId)
            .ToListAsync(cancellationToken));
        await _context.Database.ExecuteSqlRawAsync("SET LOCAL work_mem = '128MB'", cancellationToken);

        var parameters = new object[]
        {
            new NpgsqlParameter("use_case", useCaseId),
            new NpgsqlParameter("user_group", userGroupId),
            new NpgsqlParameter("cids", rights.Select(r => r.ClassificationId).ToArray()),
            new NpgsqlParameter("pids", rights.Select(r => r.PropertyId).ToArray()),
            new NpgsqlParameter("rs", rights.Select(r => (int)r.Right).ToArray()),
        };

        // The rights given, and with merge those the rows have where none is given.
        await _context.Database.ExecuteSqlRawAsync($"""
            CREATE TEMP TABLE rule_source ON COMMIT DROP AS
            SELECT @use_case::uuid AS u, @user_group::uuid AS g, f.cid COLLATE "C" AS cid, f.pid COLLATE "C" AS pid, f.r
            FROM unnest(@cids, @pids, @rs) AS f(cid, pid, r)
            {(merge ? """
                UNION ALL
                SELECT a.usecase_id, a.usergroup_id, a.guideline_classification_id COLLATE "C", a.guidline_classification_property_id COLLATE "C", a."right"
                FROM accessright a
                WHERE a.usecase_id = @use_case AND a.usergroup_id = @user_group
                  AND NOT EXISTS (SELECT 1 FROM unnest(@cids, @pids) AS f(cid, pid)
                      WHERE f.cid = a.guideline_classification_id AND f.pid = a.guidline_classification_property_id)
                """ : string.Empty)};
            ANALYZE rule_source;
            """, parameters, cancellationToken);

        var skipped = (await _context.Database.SqlQueryRaw<int>("""
            SELECT count(*)::int AS "Value"
            FROM unnest(@cids, @pids) AS f(cid, pid)
            WHERE NOT EXISTS (SELECT 1 FROM guideline_classification_property cp
                WHERE cp.classification_identifier = f.cid AND cp.property_identifier = f.pid)
            """, new NpgsqlParameter("cids", rights.Select(r => r.ClassificationId).ToArray()), new NpgsqlParameter("pids", rights.Select(r => r.PropertyId).ToArray()))
            .ToListAsync(cancellationToken)).Single();

        await _context.Database.ExecuteSqlRawAsync(
            "DELETE FROM access_rule WHERE use_case_id = @use_case AND user_group_id = @user_group",
            [new NpgsqlParameter("use_case", useCaseId), new NpgsqlParameter("user_group", userGroupId)], cancellationToken);
        await _context.Database.ExecuteSqlRawAsync(AccessRuleSql.DeriveFromRuleSource, cancellationToken);

        var derived = await _context.AccessRules.AsNoTracking()
            .Where(r => r.UseCaseId == useCaseId && r.UserGroupId == userGroupId)
            .ToListAsync(cancellationToken);
        CheckLimits(before, CountRules(derived));

        _context.RightsPublicationRequests.Add(new RightsPublicationRequest(useCaseId, userGroupId));
        await _context.SaveChangesAsync(cancellationToken);
        if (derived.Count == 0)
            await RemoveRowsWithoutRulesAsync(useCaseId, userGroupId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return (derived.Count, skipped);
    }

    /// <inheritdoc />
    public async Task<AccessRuleExpansion?> ExpandAsync(Guid useCaseId, Guid userGroupId, CancellationToken cancellationToken = default)
    {
        if (!await _context.AccessRules.AnyAsync(r => r.UseCaseId == useCaseId && r.UserGroupId == userGroupId, cancellationToken))
            return null;

        using var timeout = BulkTimeout();
        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
        await _context.Database.ExecuteSqlRawAsync("SET LOCAL work_mem = '128MB'", cancellationToken);

        NpgsqlParameter[] Pair() => [new("use_case", useCaseId), new("user_group", userGroupId)];
        await _context.Database.ExecuteSqlRawAsync(AccessRuleSql.ExpandIntoRuleRows, Pair(), cancellationToken);
        var updated = await _context.Database.ExecuteSqlRawAsync(AccessRuleSql.UpdateRows, cancellationToken);
        var deleted = await _context.Database.ExecuteSqlRawAsync(AccessRuleSql.DeleteRows, cancellationToken);
        var created = await _context.Database.ExecuteSqlRawAsync(AccessRuleSql.InsertRows, Pair(), cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return new AccessRuleExpansion(created, updated, deleted);
    }

    /// <summary>
    /// Removes the rows of a pair left without any rule on every property the projection holds, in the
    /// open transaction: without a rule everything is None. The expansion leaves a pair without rules alone.
    /// </summary>
    /// <remarks>
    /// Nearly every row of the pair matches, so PostgreSQL hashes the classification properties instead of
    /// searching the index per row; the work memory keeps that hash off the disk.
    /// </remarks>
    private async Task RemoveRowsWithoutRulesAsync(Guid useCaseId, Guid userGroupId, CancellationToken cancellationToken)
    {
        await _context.Database.ExecuteSqlRawAsync("SET LOCAL work_mem = '128MB'", cancellationToken);
        await _context.Database.ExecuteSqlRawAsync("""
            DELETE FROM accessright a
            WHERE a.usecase_id = @use_case AND a.usergroup_id = @user_group
              AND EXISTS (SELECT 1 FROM guideline_classification_property cp
                  WHERE cp.classification_identifier = a.guideline_classification_id AND cp.property_identifier = a.guidline_classification_property_id)
            """, [new NpgsqlParameter("use_case", useCaseId), new NpgsqlParameter("user_group", userGroupId)], cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AccessRuleTarget>> GetUnheldAsync(IReadOnlyCollection<AccessRuleTarget> targets, CancellationToken cancellationToken = default)
    {
        if (targets.Count == 0)
            return [];

        var guidelineIds = targets.Select(t => t.GuidelineId).Distinct().ToList();
        var classIds = targets.Where(t => t.Kind != AccessRuleKind.Guideline).Select(t => t.ClassificationIdentifier).Distinct(StringComparer.Ordinal).ToList();
        var propertyClassIds = targets.Where(t => t.Kind == AccessRuleKind.Property).Select(t => t.ClassificationIdentifier).Distinct(StringComparer.Ordinal).ToList();

        var classes = (await _context.Set<ProjectedClassification>()
                .Where(c => guidelineIds.Contains(c.GuidelineId) && classIds.Contains(c.Identifier))
                .Select(c => new { c.GuidelineId, c.Identifier })
                .ToListAsync(cancellationToken))
            .Select(c => (c.GuidelineId, c.Identifier))
            .ToHashSet();
        var guidelines = (await _context.Set<ProjectedClassification>()
                .Where(c => guidelineIds.Contains(c.GuidelineId))
                .Select(c => c.GuidelineId)
                .Distinct()
                .ToListAsync(cancellationToken))
            .ToHashSet();
        var properties = propertyClassIds.Count == 0
            ? []
            : (await _context.Set<ProjectedClassificationProperty>()
                    .Where(p => guidelineIds.Contains(p.GuidelineId) && propertyClassIds.Contains(p.ClassificationIdentifier) && p.PropertyIdentifier != null)
                    .Select(p => new { p.GuidelineId, p.ClassificationIdentifier, p.PropertyIdentifier })
                    .Distinct()
                    .ToListAsync(cancellationToken))
                .Select(p => (p.GuidelineId, p.ClassificationIdentifier, p.PropertyIdentifier!))
                .ToHashSet();

        return targets.Where(t => t.Kind switch
            {
                AccessRuleKind.Guideline => !guidelines.Contains(t.GuidelineId),
                AccessRuleKind.Class => !classes.Contains((t.GuidelineId, t.ClassificationIdentifier)),
                _ => !properties.Contains((t.GuidelineId, t.ClassificationIdentifier, t.PropertyIdentifier)),
            })
            .ToList();
    }

    /// <summary>The rules per guideline.</summary>
    private static Dictionary<Guid, int> CountRules(IEnumerable<AccessRule> rules) =>
        rules.GroupBy(r => r.GuidelineId).ToDictionary(g => g.Key, g => g.Count());

    /// <summary>Refuses a guideline that ends above the limit with more rules than it had.</summary>
    private static void CheckLimits(Dictionary<Guid, int> before, Dictionary<Guid, int> after)
    {
        foreach (var (guidelineId, count) in after)
        {
            if (count > AccessRuleLimits.Max && count > before.GetValueOrDefault(guidelineId))
                throw new AccessRuleLimitException(guidelineId, count);
        }
    }

    /// <summary>Raises the command timeout of the context until disposed.</summary>
    private IDisposable BulkTimeout()
    {
        var previous = _context.Database.GetCommandTimeout();
        _context.Database.SetCommandTimeout(BulkCommandTimeout);
        return new Restore(() => _context.Database.SetCommandTimeout(previous));
    }

    private sealed class Restore(Action restore) : IDisposable
    {
        public void Dispose() => restore();
    }
}
