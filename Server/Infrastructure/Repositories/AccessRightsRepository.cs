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
using Microsoft.EntityFrameworkCore;
using System.Web;

namespace Gaeco.Access.Infrastructure.Repositories;

/// <summary>
/// Repository for the access rights rows: what the rules of a use case and user group expand to, and
/// what the publication sends. They are written only by the expansion (see <see cref="AccessRulesRepository"/>).
/// </summary>
/// <remarks>
/// Every change also writes a <see cref="RightsPublicationRequest"/> for the affected use case and
/// user group, saved together with it, so the publication on the Gaeco.Access.Contracts topic follows.
/// </remarks>
public class AccessRightsRepository : IAccessRightsRepository
{
    private readonly AccessRightDbContext _context;

    /// <summary>
    /// Initializes a new instance of the <see cref="AccessRightsRepository"/> class.
    /// </summary>
    /// <param name="context">The database context for access rights.</param>
    public AccessRightsRepository(AccessRightDbContext context)
    {
        _context = context;
    }

    /// <inheritdoc />
    public IAsyncEnumerable<ListedAccessRight> StreamAccessRightsAsync(Guid? useCaseId, Guid? userGroupId)
    {
        // Untracked and streamed: all rights of an installation can exceed the memory of the service.
        var rights = _context.AccessRights.AsNoTracking();
        if (useCaseId is { } u)
            rights = rights.Where(ar => ar.UseCaseId == u);
        if (userGroupId is { } g)
            rights = rights.Where(ar => ar.UserGroupId == g);

        return rights
            .WithFacts(_context)
            .AsAsyncEnumerable()
            .Select(facts => new ListedAccessRight(facts.Right, facts.OrphanReason()));
    }

    /// <summary>
    /// Gets an access right by its ID.
    /// </summary>
    /// <param name="id">The ID of the access right to be retrieved.</param>
    /// <returns>The access right with the specified ID.</returns>
    public async Task<AccessRight> GetAccessRightAsync(string id)
    {
        var accessRight = await _context.AccessRights.SingleOrDefaultAsync(u => u.Id == id);

        if (accessRight == null)
            throw new OperationCanceledException("Access Right not found");

        return accessRight;
    }

    /// <summary>
    /// Gets access rights by use case ID and user group ID.
    /// </summary>
    /// <param name="useCaseId">The use case ID.</param>
    /// <param name="userGroupId">The user group ID.</param>
    /// <returns>A list of access rights for the specified use case and user group.</returns>
    public async Task<IEnumerable<AccessRight>> GetAccessRightsByUseCaseUserGroupAsync(string useCaseId, string userGroupId)
    {
        if (!Guid.TryParse(useCaseId, out var useCase) || !Guid.TryParse(userGroupId, out var userGroup))
            return [];

        var accessRights = await _context.AccessRights
        .AsNoTracking()
        .Where(ar => ar.UseCaseId == useCase && ar.UserGroupId == userGroup)
        .ToListAsync();

        return accessRights;
    }

    /// <summary>
    /// Gets access rights by use case ID, user group ID, and classification ID.
    /// </summary>
    /// <param name="useCaseId">The use case ID.</param>
    /// <param name="userGroupId">The user group ID.</param>
    /// <param name="classificationId">The classification ID.</param>
    /// <returns>A list of access rights for the specified use case, user group, and classification.</returns>
    public async Task<IEnumerable<AccessRight>> GetAccessRightsByUseCaseUserGroupClassificationAsync(string useCaseId, string userGroupId, string classificationId)
    {
        // classificationId beeing decoded to match the entry in the database.
        var decodedClassificationId = HttpUtility.UrlDecode(classificationId);
        if (!Guid.TryParse(useCaseId, out var useCase) || !Guid.TryParse(userGroupId, out var userGroup))
            return [];

        var accessRights = await _context.AccessRights
        .AsNoTracking()
        .Where(ar => ar.UseCaseId == useCase
                     && ar.UserGroupId == userGroup
                     && ar.GuidelineClassificationId == decodedClassificationId)
        .ToListAsync();

        return accessRights;
    }

    /// <inheritdoc />
    public Task<int> RequestPublicationOfUseCaseAsync(Guid useCaseId, CancellationToken cancellationToken = default) =>
        _context.RequestPublicationOfAsync(
            _context.AccessRights.Where(ar => ar.UseCaseId == useCaseId).Select(ar => new RightsPair { UseCaseId = ar.UseCaseId, UserGroupId = ar.UserGroupId })
                .Union(_context.AccessRules.Where(r => r.UseCaseId == useCaseId).Select(r => new RightsPair { UseCaseId = r.UseCaseId, UserGroupId = r.UserGroupId }))
                .Union(_context.ClassificationRightsPublications.Where(p => p.UseCaseId == useCaseId).Select(p => new RightsPair { UseCaseId = p.UseCaseId, UserGroupId = p.UserGroupId })),
            cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<string, AccessRightOrphanReason>> GetOrphanReasonsAsync(
        IReadOnlyCollection<string>? accessRightIds,
        CancellationToken cancellationToken = default)
    {
        if (accessRightIds is { Count: 0 })
            return new Dictionary<string, AccessRightOrphanReason>();

        var rights = _context.AccessRights.AsNoTracking();
        if (accessRightIds is not null)
            rights = rights.Where(ar => accessRightIds.Contains(ar.Id));

        var orphaned = await rights.WithFacts(_context).Orphaned().ToListAsync(cancellationToken);
        return orphaned.ToDictionary(f => f.Right.Id, f => f.OrphanReason()!.Value);
    }

    /// <inheritdoc />
    public async Task<int> DeleteOrphanedAccessRightsAsync(Guid? useCaseId, Guid? userGroupId, CancellationToken cancellationToken = default)
    {
        var rights = _context.AccessRights.AsQueryable();
        if (useCaseId is { } u)
            rights = rights.Where(ar => ar.UseCaseId == u);
        if (userGroupId is { } g)
            rights = rights.Where(ar => ar.UserGroupId == g);

        var toDelete = await rights.Orphaned(_context).ToListAsync(cancellationToken);
        if (toDelete.Count == 0)
            return 0;

        _context.AccessRights.RemoveRange(toDelete);
        foreach (var pair in toDelete.Select(ar => (ar.UseCaseId, ar.UserGroupId)).Distinct())
            _context.RightsPublicationRequests.Add(new RightsPublicationRequest(pair.UseCaseId, pair.UserGroupId));

        await _context.SaveChangesAsync(cancellationToken);
        return toDelete.Count;
    }
}
