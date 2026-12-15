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
using Gaeco.Access.Domain.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Gaeco.Access.Infrastructure.Repositories;

/// <inheritdoc />
public class UserGroupPublicationRepository : IUserGroupPublicationRepository
{
    /// <summary>The key of the PostgreSQL advisory lock of the user group publication ("ACGROUPS").</summary>
    internal const long PublishingLockKey = 0x4143_4752_4F55_5053;

    private readonly AccessRightDbContext _context;

    /// <summary>Initializes a new instance of the <see cref="UserGroupPublicationRepository"/> class.</summary>
    /// <param name="context">The database context.</param>
    public UserGroupPublicationRepository(AccessRightDbContext context)
    {
        _context = context;
    }

    /// <inheritdoc />
    public Task<IAsyncDisposable?> TryLockPublishingAsync(CancellationToken ct = default) =>
        PublishingLock.TryTakeAsync(_context, PublishingLockKey, ct);

    /// <inheritdoc />
    public Task<TopicPosition?> GetPositionAsync(string topic, CancellationToken ct = default) =>
        _context.TopicPositions.SingleOrDefaultAsync(p => p.Topic == topic, ct);

    /// <inheritdoc />
    public void Add(TopicPosition position) => _context.TopicPositions.Add(position);

    /// <inheritdoc />
    public async Task<IReadOnlyList<UserGroup>> GetUserGroupsAsync(CancellationToken ct = default) =>
        await _context.UserGroups.AsNoTracking().Where(g => g.MissingSince == null).ToListAsync(ct);

    /// <inheritdoc />
    public Task<Dictionary<Guid, UserGroupPublication>> GetPublicationsAsync(CancellationToken ct = default) =>
        _context.UserGroupPublications.ToDictionaryAsync(p => p.UserGroupId, ct);

    /// <inheritdoc />
    public void Add(UserGroupPublication publication) => _context.UserGroupPublications.Add(publication);

    /// <inheritdoc />
    public void Remove(UserGroupPublication publication) => _context.UserGroupPublications.Remove(publication);

    /// <inheritdoc />
    public Task SaveChangesAsync(CancellationToken ct = default) => _context.SaveChangesAsync(ct);
}
