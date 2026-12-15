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

namespace Gaeco.Access.Domain.Repositories;

/// <summary>
/// Interface for accessing and managing access rights in the database.
/// </summary>
public interface IAccessRightsRepository
{

    /// <summary>
    /// Retrieves an access right by its ID.
    /// </summary>
    /// <param name="id">The ID of the access right.</param>
    /// <returns>A task that represents the asynchronous operation. 
    /// The task result contains the AccessRightDb object.</returns>
    Task<AccessRight> GetAccessRightAsync(string id);

    /// <summary>
    /// Streams the access rights, of one use case, one user group, both or all, each with why it is
    /// orphaned (as <see cref="GetOrphanReasonsAsync"/> names it). Read row by row while the caller
    /// enumerates, so no list of them is held in memory.
    /// </summary>
    /// <param name="useCaseId">The use case, or null for all.</param>
    /// <param name="userGroupId">The user group, or null for all.</param>
    IAsyncEnumerable<ListedAccessRight> StreamAccessRightsAsync(Guid? useCaseId, Guid? userGroupId);

    /// <summary>
    /// Retrieves access rights by use case ID and user group ID.
    /// </summary>
    /// <param name="useCaseId">The ID of the use case.</param>
    /// <param name="userGroupId">The ID of the user group.</param>
    /// <returns>A task that represents the asynchronous operation. 
    /// The task result contains an IEnumerable of AccessRightDb objects.</returns>
    Task<IEnumerable<AccessRight>> GetAccessRightsByUseCaseUserGroupAsync(string useCaseId, string userGroupId);

    /// <summary>
    /// Retrieves access rights by use case ID, user group ID, and classification ID.
    /// </summary>
    /// <param name="useCaseId">The ID of the use case.</param>
    /// <param name="userGroupId">The ID of the user group.</param>
    /// <param name="classificationId">The ID of the classification.</param>
    /// <returns>A task that represents the asynchronous operation. 
    /// The task result contains an IEnumerable of AccessRightDb objects.</returns>
    Task<IEnumerable<AccessRight>> GetAccessRightsByUseCaseUserGroupClassificationAsync(string useCaseId, string userGroupId, string classificationId);

    /// <summary>
    /// Requests the publication of every user group with access rights, rules or published rights in a
    /// use case, saved at once.
    /// </summary>
    /// <remarks>Opens no transaction of its own, so it joins the projection's transaction for the event.</remarks>
    /// <param name="useCaseId">The UseCaseService id of the use case.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The number of use case and user group pairs requested.</returns>
    Task<int> RequestPublicationOfUseCaseAsync(Guid useCaseId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Why access rights are orphaned: Keycloak lost their user group, the use case projection lacks
    /// their use case, or the guideline projection their classification or its property (in that order
    /// of precedence). Active rights are left out.
    /// </summary>
    /// <param name="accessRightIds">The access rights to look at, or null for all.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The reason by access right id, for the orphaned ones.</returns>
    Task<IReadOnlyDictionary<string, AccessRightOrphanReason>> GetOrphanReasonsAsync(
        IReadOnlyCollection<string>? accessRightIds,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes the orphaned access rights, of one use case and user group or of all, and requests the
    /// publication of every affected pair, saved together. Their rights are not published while
    /// orphaned, so the publication finds nothing to send unless one became active in the meantime.
    /// </summary>
    /// <param name="useCaseId">The use case whose orphaned rights to delete, or null for all use cases.</param>
    /// <param name="userGroupId">The user group whose orphaned rights to delete, or null for all user groups.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The number of deleted access rights.</returns>
    Task<int> DeleteOrphanedAccessRightsAsync(Guid? useCaseId, Guid? userGroupId, CancellationToken cancellationToken = default);
}
