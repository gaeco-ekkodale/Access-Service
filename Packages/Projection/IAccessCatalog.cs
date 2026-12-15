// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Projection.Entities;
using Gaeco.Access.Contracts;

namespace Gaeco.Access.Projection;

/// <summary>Reads the access projection. Scoped.</summary>
/// <remarks>
/// <para>
/// A user's rights are the union of the rights of their groups: per property the strongest right of
/// any of the groups (<see cref="AccessRights.Strongest"/>). The <c>Effective</c> reads merge the groups
/// that way, in SQL; <see cref="GetGroupRightsAsync"/> keeps them apart.
/// </para>
/// <para>
/// Identifiers are matched exactly (collation "C"). Results are ordered ordinally in SQL by
/// classification identifier, then property identifier, except those of <see cref="StreamRightsAsync"/>.
/// Every read selects rows of the rights table by its key (use case, user group, classification) or its
/// index on the classification. For joins of your own use <see cref="IAccessQueries"/>.
/// </para>
/// </remarks>
public interface IAccessCatalog
{
    /// <summary>The classifications <see cref="StreamEffectiveRightsAsync"/> reads at a time.</summary>
    const int StreamChunk = 100;

    /// <summary>
    /// The rights the groups together have in the use case, one entry per classification and property
    /// with the strongest right of any of the groups.
    /// </summary>
    /// <param name="useCaseId">The UseCaseService id of the use case.</param>
    /// <param name="userGroupIds">The Keycloak ids of the user's groups.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    Task<IReadOnlyList<ClassificationPropertyRight>> GetEffectiveRightsAsync(
        Guid useCaseId, IEnumerable<Guid> userGroupIds, CancellationToken cancellationToken = default);

    /// <summary>
    /// The same entries as <see cref="GetEffectiveRightsAsync(Guid, IEnumerable{Guid}, CancellationToken)"/>, in
    /// the same order, streamed: the rights are read <see cref="StreamChunk"/> classifications at a
    /// time, so only those are in memory, not the whole use case (for an IFC guideline hundreds of
    /// thousands of properties).
    /// </summary>
    /// <param name="useCaseId">The UseCaseService id of the use case.</param>
    /// <param name="userGroupIds">The Keycloak ids of the user's groups.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    IAsyncEnumerable<ClassificationPropertyRight> StreamEffectiveRightsAsync(
        Guid useCaseId, IEnumerable<Guid> userGroupIds, CancellationToken cancellationToken = default);

    /// <summary>
    /// The rights the groups together have on the properties of the given classifications in the use
    /// case, one entry per classification and property with the strongest right of any of the groups.
    /// Reads only those classifications.
    /// </summary>
    /// <param name="useCaseId">The UseCaseService id of the use case.</param>
    /// <param name="userGroupIds">The Keycloak ids of the user's groups.</param>
    /// <param name="classificationIdentifiers">The identifiers of the classifications.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    Task<IReadOnlyList<ClassificationPropertyRight>> GetEffectiveRightsAsync(
        Guid useCaseId, IEnumerable<Guid> userGroupIds, IReadOnlyCollection<string> classificationIdentifiers, CancellationToken cancellationToken = default);

    /// <summary>
    /// The rights the groups together have on the properties of one classification in the use case,
    /// one entry per property with the strongest right of any of the groups.
    /// </summary>
    /// <param name="useCaseId">The UseCaseService id of the use case.</param>
    /// <param name="userGroupIds">The Keycloak ids of the user's groups.</param>
    /// <param name="classificationIdentifier">The identifier of the classification.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    Task<IReadOnlyList<PropertyAccessRight>> GetEffectiveRightsAsync(
        Guid useCaseId, IEnumerable<Guid> userGroupIds, string classificationIdentifier, CancellationToken cancellationToken = default);

    /// <summary>The rights of one user group in the use case, as projected.</summary>
    /// <param name="useCaseId">The UseCaseService id of the use case.</param>
    /// <param name="userGroupId">The Keycloak id of the user group.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    Task<IReadOnlyList<ClassificationPropertyRight>> GetGroupRightsAsync(
        Guid useCaseId, Guid userGroupId, CancellationToken cancellationToken = default);

    /// <summary>
    /// The rights as projected, groups apart: one entry per use case, user group and classification,
    /// streamed from one query in no particular order. A filter left null matches every row; an empty
    /// one matches none. Finish the enumeration before the next query on the same scope.
    /// </summary>
    /// <param name="useCaseId">The UseCaseService id of the use case, or null for all use cases.</param>
    /// <param name="userGroupIds">The Keycloak ids of the user groups, or null for all groups.</param>
    /// <param name="classificationIdentifiers">The identifiers of the classifications, or null for all.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    IAsyncEnumerable<ClassificationRightsInfo> StreamRightsAsync(
        Guid? useCaseId = null,
        IEnumerable<Guid>? userGroupIds = null,
        IReadOnlyCollection<string>? classificationIdentifiers = null,
        CancellationToken cancellationToken = default);

    /// <summary>The use cases in which any of the groups has a right, ordered.</summary>
    /// <param name="userGroupIds">The Keycloak ids of the user's groups.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    Task<IReadOnlyList<Guid>> GetUseCaseIdsAsync(IEnumerable<Guid> userGroupIds, CancellationToken cancellationToken = default);

    /// <summary>
    /// The ids of the groups the <c>groups</c> claim of a token names, ordered. A claim starting with
    /// <c>/</c> is a full path (the platform's token mapper sends paths) and matches
    /// <see cref="UserGroupInfo.Path"/>; any other claim matches the name of a top-level group. Unknown
    /// groups are left out.
    /// </summary>
    /// <param name="groupClaims">The values of the <c>groups</c> claim.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    Task<IReadOnlyList<Guid>> ResolveUserGroupIdsAsync(IEnumerable<string> groupClaims, CancellationToken cancellationToken = default);

    /// <summary>All user groups, ordered ordinally by path.</summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    Task<IReadOnlyList<UserGroupInfo>> GetUserGroupsAsync(CancellationToken cancellationToken = default);
}

/// <summary>A user group, as <see cref="IAccessCatalog"/> returns it.</summary>
/// <param name="UserGroupId">The Keycloak id of the group.</param>
/// <param name="Name">The name of the group.</param>
/// <param name="Path">The full path of the group, e.g. <c>/Planners</c>.</param>
public sealed record UserGroupInfo(Guid UserGroupId, string Name, string Path);

/// <summary>The rights of one user group on the properties of one classification within one use case.</summary>
/// <param name="UseCaseId">The UseCaseService id of the use case.</param>
/// <param name="UserGroupId">The Keycloak id of the user group.</param>
/// <param name="ClassificationIdentifier">The identifier of the classification.</param>
/// <param name="Properties">One right per property, at least one, ordered ordinally by property identifier.</param>
public sealed record ClassificationRightsInfo(
    Guid UseCaseId, Guid UserGroupId, string ClassificationIdentifier, IReadOnlyList<PropertyAccessRight> Properties);

/// <summary>
/// Untracked queries over the projection tables, e.g. to join them with the service's own data in SQL.
/// Scoped. Only the package writes the tables.
/// </summary>
public interface IAccessQueries
{
    /// <summary>
    /// One row per use case, user group and classification with rights, the properties in the row.
    /// Filter by the key columns; <c>EF.Functions.JsonExists(r.Properties, propertyIdentifier)</c> and
    /// <c>EF.Functions.JsonContains(r.Properties, json)</c> filter by the properties in SQL.
    /// </summary>
    IQueryable<ProjectedClassificationRights> ClassificationRights { get; }

    /// <summary>One row per user group.</summary>
    IQueryable<ProjectedUserGroup> UserGroups { get; }
}

/// <summary>A right on a property of a classification.</summary>
/// <param name="ClassificationIdentifier">The identifier of the classification.</param>
/// <param name="PropertyIdentifier">The identifier of the property.</param>
/// <param name="Right"><see cref="AccessRights.Read"/> or <see cref="AccessRights.Write"/>.</param>
public sealed record ClassificationPropertyRight(string ClassificationIdentifier, string PropertyIdentifier, string Right)
{
    /// <summary>Whether the property may be written.</summary>
    public bool CanWrite => Right == AccessRights.Write;
}

/// <summary>A right on a property, within a known classification.</summary>
/// <param name="PropertyIdentifier">The identifier of the property.</param>
/// <param name="Right"><see cref="AccessRights.Read"/> or <see cref="AccessRights.Write"/>.</param>
public sealed record PropertyAccessRight(string PropertyIdentifier, string Right)
{
    /// <summary>Whether the property may be written.</summary>
    public bool CanWrite => Right == AccessRights.Write;
}
