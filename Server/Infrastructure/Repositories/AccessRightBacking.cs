// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Linq.Expressions;
using Gaeco.Access.Domain.Models;
using Gaeco.Access.Domain.Models.Enums;
using Gaeco.Guideline.Projection.Entities;
using Gaeco.UseCase.Projection.Entities;

namespace Gaeco.Access.Infrastructure.Repositories;

/// <summary>
/// Whether the projections back an access right: the use case projection holds its use case, a
/// classification with its identifier in any guideline has its property, and Keycloak has not lost its
/// user group. Backed rights are active and published; the others are orphaned and not published. Those
/// of a deleted use case are removed in the background, the others kept until an admin deletes them.
/// </summary>
internal static class AccessRightBacking
{
    /// <summary>The one rule: a right is orphaned when its user group, use case or property is missing.</summary>
    private static readonly Expression<Func<AccessRightFacts, bool>> IsOrphanedRule =
        f => f.UserGroupMissing || !f.HasUseCase || !f.HasProperty;

    private static readonly Func<AccessRightFacts, bool> IsOrphaned = IsOrphanedRule.Compile();

    /// <summary>
    /// The access rights of <paramref name="rights"/> with what the projections and Keycloak hold of them,
    /// each fact an EXISTS that the database drops again when a query does not use it.
    /// </summary>
    public static IQueryable<AccessRightFacts> WithFacts(this IQueryable<AccessRight> rights, AccessRightDbContext context)
    {
        var useCases = context.Set<ProjectedUseCase>();
        var classifications = context.Set<ProjectedClassification>();
        var properties = context.Set<ProjectedClassificationProperty>();
        var missingGroups = context.UserGroups.Where(g => g.MissingSince != null);
        return rights.Select(r => new AccessRightFacts
        {
            Right = r,
            UserGroupMissing = missingGroups.Any(g => g.Id == r.UserGroupId),
            HasUseCase = useCases.Any(u => u.UseCaseId == r.UseCaseId),
            HasClassification = classifications.Any(c => c.Identifier == r.GuidelineClassificationId),
            HasProperty = properties.Any(p => p.ClassificationIdentifier == r.GuidelineClassificationId && p.PropertyIdentifier == r.GuidlineClassificationPropertyId),
        });
    }

    /// <summary>The facts of the orphaned rights among <paramref name="facts"/>.</summary>
    public static IQueryable<AccessRightFacts> Orphaned(this IQueryable<AccessRightFacts> facts) => facts.Where(IsOrphanedRule);

    /// <summary>The access rights of <paramref name="rights"/> that are orphaned.</summary>
    public static IQueryable<AccessRight> Orphaned(this IQueryable<AccessRight> rights, AccessRightDbContext context) =>
        rights.WithFacts(context).Orphaned().Select(f => f.Right);

    /// <summary>
    /// The access rights of <paramref name="rights"/> whose use case the projection holds and whose
    /// user group Keycloak has not lost: backed except for the check of the property.
    /// </summary>
    public static IQueryable<AccessRight> WithBackedPair(this IQueryable<AccessRight> rights, AccessRightDbContext context) =>
        rights.WithFacts(context).Where(f => f.HasUseCase && !f.UserGroupMissing).Select(f => f.Right);

    /// <summary>
    /// Why the right is orphaned, or null while it is backed. A missing user group wins over a missing
    /// use case, that over a missing classification, that over a missing property.
    /// </summary>
    public static AccessRightOrphanReason? OrphanReason(this AccessRightFacts facts) =>
        !IsOrphaned(facts) ? null
        : facts.UserGroupMissing ? AccessRightOrphanReason.UserGroupMissing
        : !facts.HasUseCase ? AccessRightOrphanReason.UseCaseMissing
        : !facts.HasClassification ? AccessRightOrphanReason.ClassificationMissing
        : AccessRightOrphanReason.PropertyMissing;
}

/// <summary>An access right with what the projections and Keycloak hold of it.</summary>
internal sealed class AccessRightFacts
{
    /// <summary>The access right.</summary>
    public AccessRight Right { get; init; } = null!;

    /// <summary>Whether Keycloak has lost its user group.</summary>
    public bool UserGroupMissing { get; init; }

    /// <summary>Whether the use case projection holds its use case.</summary>
    public bool HasUseCase { get; init; }

    /// <summary>Whether a classification with its identifier exists in any guideline.</summary>
    public bool HasClassification { get; init; }

    /// <summary>Whether such a classification has its property.</summary>
    public bool HasProperty { get; init; }
}
