// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.ComponentModel.DataAnnotations.Schema;
using System.Runtime.CompilerServices;
using Gaeco.Access.Projection.Entities;
using Microsoft.EntityFrameworkCore;
using Gaeco.Access.Contracts;
using static Gaeco.Access.Projection.Internal.ProjectionDb;

namespace Gaeco.Access.Projection.Internal;

internal sealed class AccessQueries<TDbContext>(TDbContext db) : IAccessQueries where TDbContext : DbContext
{
    public IQueryable<ProjectedClassificationRights> ClassificationRights => db.Set<ProjectedClassificationRights>().AsNoTracking();

    public IQueryable<ProjectedUserGroup> UserGroups => db.Set<ProjectedUserGroup>().AsNoTracking();
}

/// <summary>A merged right as the catalog's SQL returns it.</summary>
internal sealed class MergedRightRow
{
    [Column("classification_identifier")]
    public string ClassificationIdentifier { get; set; } = string.Empty;

    [Column("property_identifier")]
    public string PropertyIdentifier { get; set; } = string.Empty;

    [Column("access_right")]
    public string Right { get; set; } = string.Empty;
}

/// <summary>Reads the projection tables, untracked; merges and orders in SQL.</summary>
internal sealed class AccessCatalog<TDbContext>(TDbContext db) : IAccessCatalog where TDbContext : DbContext
{
    private readonly AccessQueries<TDbContext> _tables = new(db);

    public async Task<IReadOnlyList<ClassificationPropertyRight>> GetEffectiveRightsAsync(
        Guid useCaseId, IEnumerable<Guid> userGroupIds, CancellationToken cancellationToken = default)
    {
        var groups = Distinct(userGroupIds);
        if (groups.Length == 0)
            return [];
        return await MergedAsync(useCaseId, groups, null, cancellationToken);
    }

    public async IAsyncEnumerable<ClassificationPropertyRight> StreamEffectiveRightsAsync(
        Guid useCaseId, IEnumerable<Guid> userGroupIds, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var groups = Distinct(userGroupIds);
        if (groups.Length == 0)
            yield break;

        var classifications = await _tables.ClassificationRights
            .Where(r => r.UseCaseId == useCaseId && groups.Contains(r.UserGroupId))
            .Select(r => r.ClassificationIdentifier)
            .Distinct()
            .OrderBy(c => c)
            .ToListAsync(cancellationToken);
        foreach (var chunk in classifications.Chunk(IAccessCatalog.StreamChunk))
        {
            foreach (var right in await MergedAsync(useCaseId, groups, chunk, cancellationToken))
                yield return right;
        }
    }

    public async Task<IReadOnlyList<ClassificationPropertyRight>> GetEffectiveRightsAsync(
        Guid useCaseId, IEnumerable<Guid> userGroupIds, IReadOnlyCollection<string> classificationIdentifiers, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(classificationIdentifiers);
        var groups = Distinct(userGroupIds);
        if (groups.Length == 0 || classificationIdentifiers.Count == 0)
            return [];
        return await MergedAsync(useCaseId, groups, classificationIdentifiers.Distinct(StringComparer.Ordinal).ToArray(), cancellationToken);
    }

    public async Task<IReadOnlyList<PropertyAccessRight>> GetEffectiveRightsAsync(
        Guid useCaseId, IEnumerable<Guid> userGroupIds, string classificationIdentifier, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(classificationIdentifier);
        var groups = Distinct(userGroupIds);
        if (groups.Length == 0)
            return [];
        return (await MergedAsync(useCaseId, groups, [classificationIdentifier], cancellationToken))
            .Select(r => new PropertyAccessRight(r.PropertyIdentifier, r.Right))
            .ToList();
    }

    public async Task<IReadOnlyList<ClassificationPropertyRight>> GetGroupRightsAsync(
        Guid useCaseId, Guid userGroupId, CancellationToken cancellationToken = default) =>
        await MergedAsync(useCaseId, [userGroupId], null, cancellationToken);

    public async IAsyncEnumerable<ClassificationRightsInfo> StreamRightsAsync(
        Guid? useCaseId = null,
        IEnumerable<Guid>? userGroupIds = null,
        IReadOnlyCollection<string>? classificationIdentifiers = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var rows = _tables.ClassificationRights;
        if (useCaseId is { } useCase)
            rows = rows.Where(r => r.UseCaseId == useCase);
        if (userGroupIds is not null)
        {
            var groups = Distinct(userGroupIds);
            rows = rows.Where(r => groups.Contains(r.UserGroupId));
        }
        if (classificationIdentifiers is not null)
        {
            var identifiers = classificationIdentifiers.Distinct(StringComparer.Ordinal).ToArray();
            rows = rows.Where(r => identifiers.Contains(r.ClassificationIdentifier));
        }
        await foreach (var row in rows
            .Select(r => new ClassificationRightsInfo(r.UseCaseId, r.UserGroupId, r.ClassificationIdentifier, r.Properties))
            .AsAsyncEnumerable()
            .WithCancellation(cancellationToken))
        {
            yield return row;
        }
    }

    public async Task<IReadOnlyList<Guid>> GetUseCaseIdsAsync(IEnumerable<Guid> userGroupIds, CancellationToken cancellationToken = default)
    {
        var groups = Distinct(userGroupIds);
        if (groups.Length == 0)
            return [];
        return await _tables.ClassificationRights
            .Where(r => groups.Contains(r.UserGroupId))
            .Select(r => r.UseCaseId)
            .Distinct()
            .OrderBy(id => id)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Guid>> ResolveUserGroupIdsAsync(IEnumerable<string> groupClaims, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(groupClaims);
        var claims = groupClaims.Where(c => !string.IsNullOrEmpty(c)).Distinct(StringComparer.Ordinal).ToList();
        if (claims.Count == 0)
            return [];

        // A top-level group's path is its name after "/".
        var paths = claims.Select(c => c.StartsWith('/') ? c : "/" + c).Distinct(StringComparer.Ordinal).ToArray();
        return await _tables.UserGroups
            .Where(g => paths.Contains(g.Path))
            .Select(g => g.UserGroupId)
            .OrderBy(id => id)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<UserGroupInfo>> GetUserGroupsAsync(CancellationToken cancellationToken = default) =>
        await _tables.UserGroups
            .OrderBy(g => g.Path)
            .ThenBy(g => g.UserGroupId)
            .Select(g => new UserGroupInfo(g.UserGroupId, g.Name, g.Path))
            .ToListAsync(cancellationToken);

    /// <summary>
    /// Per classification and property the strongest right of the groups' rows, ordered ordinally; only
    /// the given classifications if any are given.
    /// </summary>
    private async Task<List<ClassificationPropertyRight>> MergedAsync(
        Guid useCaseId, Guid[] groups, string[]? classificationIdentifiers, CancellationToken cancellationToken)
    {
        var rows = await db.Database.SqlQueryRaw<MergedRightRow>($"""
            SELECT r.classification_identifier, p.key AS property_identifier,
                CASE WHEN bool_or(p.value = @write) THEN @write ELSE @read END AS access_right
            FROM {db.Table<ProjectedClassificationRights>()} r CROSS JOIN LATERAL jsonb_each_text(r.properties) AS p(key, value)
            WHERE r.use_case_id = @useCase AND r.user_group_id = ANY(@groups)
                {(classificationIdentifiers is null ? "" : "AND r.classification_identifier = ANY(@classifications)")}
            GROUP BY r.classification_identifier, p.key
            ORDER BY r.classification_identifier, p.key COLLATE "C"
            """,
            [
                Parameter("useCase", useCaseId),
                Parameter("groups", groups),
                Text("write", AccessRights.Write),
                Text("read", AccessRights.Read),
                .. classificationIdentifiers is null ? [] : new object[] { Parameter("classifications", classificationIdentifiers) },
            ]).ToListAsync(cancellationToken);
        return rows.Select(r => new ClassificationPropertyRight(r.ClassificationIdentifier, r.PropertyIdentifier, r.Right)).ToList();
    }

    private static Guid[] Distinct(IEnumerable<Guid> userGroupIds)
    {
        ArgumentNullException.ThrowIfNull(userGroupIds);
        return userGroupIds.Distinct().ToArray();
    }
}
