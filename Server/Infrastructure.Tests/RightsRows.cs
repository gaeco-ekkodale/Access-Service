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
using Gaeco.Access.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Gaeco.Access.Infrastructure.Tests;

/// <summary>
/// Writes access right rows of a use case and user group without rules, as an expansion leaves them, so
/// tests of the publication can set rights per property. A pair without rules is published as its rows are.
/// </summary>
internal static class RightsRows
{
    /// <summary>
    /// Derives the rules of every use case and user group with rows from <c>accessright</c>, in the
    /// caller's transaction; see <see cref="AccessRuleSql.DeriveFromRuleSource"/>.
    /// </summary>
    public static readonly string DeriveRulesFromAllRows = $"""
        SET LOCAL work_mem = '128MB';
        CREATE TEMP TABLE rule_source ON COMMIT DROP AS
        SELECT usecase_id AS u, usergroup_id AS g, guideline_classification_id COLLATE "C" AS cid,
            guidline_classification_property_id COLLATE "C" AS pid, "right" AS r
        FROM accessright;
        ANALYZE rule_source;
        {AccessRuleSql.DeriveFromRuleSource}
        """;

    /// <summary>
    /// Makes <paramref name="rights"/> the rows of the pair on every property the guideline projection
    /// holds; rows of properties it does not hold stay. None is no row. Requests the publication.
    /// </summary>
    public static async Task ReplaceAsync(IServiceProvider services, Guid useCaseId, Guid userGroupId, IEnumerable<AccessRight> rights, CancellationToken ct)
    {
        await using var scope = services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AccessRightDbContext>();
        await context.Database.ExecuteSqlRawAsync("""
            DELETE FROM accessright a
            WHERE a.usecase_id = {0} AND a.usergroup_id = {1}
              AND EXISTS (SELECT 1 FROM guideline_classification_property cp
                  WHERE cp.classification_identifier = a.guideline_classification_id AND cp.property_identifier = a.guidline_classification_property_id)
            """, [useCaseId, userGroupId], ct);
        var held = await context.AccessRights
            .Where(a => a.UseCaseId == useCaseId && a.UserGroupId == userGroupId)
            .Select(a => new { a.GuidelineClassificationId, a.GuidlineClassificationPropertyId })
            .ToListAsync(ct);
        foreach (var right in rights.Where(r => r.Right != PropertyRight.None))
        {
            if (held.Any(h => h.GuidelineClassificationId == right.GuidelineClassificationId && h.GuidlineClassificationPropertyId == right.GuidlineClassificationPropertyId))
                continue;
            context.AccessRights.Add(new AccessRight(Guid.NewGuid().ToString(), right.Name, right.GuidelineClassificationId, userGroupId, useCaseId,
                right.GuidlineClassificationPropertyId, right.Right));
        }
        context.RightsPublicationRequests.Add(new RightsPublicationRequest(useCaseId, userGroupId));
        await context.SaveChangesAsync(ct);
    }
}
