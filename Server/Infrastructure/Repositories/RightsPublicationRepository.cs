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
using Microsoft.EntityFrameworkCore;

namespace Gaeco.Access.Infrastructure.Repositories;

/// <inheritdoc />
public class RightsPublicationRepository : IRightsPublicationRepository
{
    /// <summary>The key of the PostgreSQL advisory lock of the rights publication ("ACRIGHTS").</summary>
    internal const long PublishingLockKey = 0x4143_5249_4748_5453;

    /// <summary>The publication records inserted per save while reconciling, to bound the memory of the change tracker.</summary>
    private const int ReconcileChunk = 2000;

    private readonly AccessRightDbContext _context;

    /// <summary>Initializes a new instance of the <see cref="RightsPublicationRepository"/> class.</summary>
    /// <param name="context">The database context.</param>
    public RightsPublicationRepository(AccessRightDbContext context)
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
    public async Task<IReadOnlyList<PendingRightsPublication>> GetPendingAsync(CancellationToken ct = default) =>
        (await _context.RightsPublicationRequests
            .GroupBy(r => new { r.UseCaseId, r.UserGroupId })
            .Select(g => new { g.Key.UseCaseId, g.Key.UserGroupId, First = g.Min(r => r.Id), Last = g.Max(r => r.Id) })
            .ToListAsync(ct))
        .OrderBy(p => p.First)
        .Select(p => new PendingRightsPublication(p.UseCaseId, p.UserGroupId, p.Last))
        .ToList();

    /// <inheritdoc />
    public Task<List<string>> GetRightClassificationsAsync(Guid useCaseId, Guid userGroupId, CancellationToken ct = default) =>
        _context.AccessRights
            .Where(r => r.UseCaseId == useCaseId && r.UserGroupId == userGroupId && r.Right != PropertyRight.None)
            .Select(r => r.GuidelineClassificationId)
            .Distinct()
            .ToListAsync(ct);

    /// <inheritdoc />
    public async Task<List<GrantedRight>> GetRightsAsync(
        Guid useCaseId, Guid userGroupId, IReadOnlyCollection<string> classificationIds, CancellationToken ct = default)
    {
        var rights = await _context.AccessRights
            .AsNoTracking()
            .Where(r => r.UseCaseId == useCaseId && r.UserGroupId == userGroupId && r.Right != PropertyRight.None
                && classificationIds.Contains(r.GuidelineClassificationId))
            .WithBackedPair(_context)
            .Select(r => new GrantedRight(r.GuidelineClassificationId, r.GuidlineClassificationPropertyId, r.Right))
            .ToListAsync(ct);
        if (rights.Count == 0)
            return rights;

        // The property fact of AccessRightBacking, as one range read of the classes' properties:
        // an EXISTS per right costs PostgreSQL one index search per row, ten times as long for IFC.
        var held = (await _context.Set<ProjectedClassificationProperty>()
                .Where(p => classificationIds.Contains(p.ClassificationIdentifier) && p.PropertyIdentifier != null)
                .Select(p => new { p.ClassificationIdentifier, p.PropertyIdentifier })
                .Distinct()
                .ToListAsync(ct))
            .Select(p => (p.ClassificationIdentifier, p.PropertyIdentifier!))
            .ToHashSet();
        rights.RemoveAll(r => !held.Contains((r.ClassificationIdentifier, r.PropertyIdentifier)));
        return rights;
    }

    /// <inheritdoc />
    public Task<Dictionary<string, string>> GetPublishedHashesAsync(Guid useCaseId, Guid userGroupId, CancellationToken ct = default) =>
        _context.ClassificationRightsPublications
            .AsNoTracking()
            .Where(p => p.UseCaseId == useCaseId && p.UserGroupId == userGroupId)
            .ToDictionaryAsync(p => p.ClassificationIdentifier, p => p.Hash, StringComparer.Ordinal, ct);

    /// <inheritdoc />
    public async Task<Dictionary<string, ClassificationRightsPublication>> GetPublicationsAsync(
        Guid useCaseId, Guid userGroupId, CancellationToken ct = default) =>
        await _context.ClassificationRightsPublications
            .Where(p => p.UseCaseId == useCaseId && p.UserGroupId == userGroupId)
            .ToDictionaryAsync(p => p.ClassificationIdentifier, StringComparer.Ordinal, ct);

    /// <inheritdoc />
    public void Add(ClassificationRightsPublication publication) => _context.ClassificationRightsPublications.Add(publication);

    /// <inheritdoc />
    public void Remove(ClassificationRightsPublication publication) => _context.ClassificationRightsPublications.Remove(publication);

    /// <inheritdoc />
    public void Forget(IEnumerable<ClassificationRightsPublication> publications)
    {
        foreach (var publication in publications)
        {
            var entry = _context.Entry(publication);
            if (entry.State == EntityState.Unchanged)
                entry.State = EntityState.Detached;
        }
    }

    /// <inheritdoc />
    public async Task RecordPublishedAsync(IReadOnlyList<(ClassificationRightsKey Key, string? Hash)> published, CancellationToken ct = default)
    {
        var last = new Dictionary<ClassificationRightsKey, string?>();
        foreach (var (key, hash) in published)
            last[key] = hash;

        foreach (var pair in last.GroupBy(c => (c.Key.UseCaseId, c.Key.UserGroupId)))
        {
            var held = await GetPublicationsAsync(pair.Key.UseCaseId, pair.Key.UserGroupId, ct);
            foreach (var (key, hash) in pair)
            {
                held.TryGetValue(key.ClassificationIdentifier, out var publication);
                if (hash is null)
                {
                    if (publication is not null)
                        Remove(publication);
                    continue;
                }
                if (publication is null)
                {
                    publication = new ClassificationRightsPublication(key.UseCaseId, key.UserGroupId, key.ClassificationIdentifier);
                    Add(publication);
                    held[key.ClassificationIdentifier] = publication;
                }
                publication.Published(hash);
            }
            await _context.SaveChangesAsync(ct);
            Forget(held.Values);
        }
        await _context.SaveChangesAsync(ct);
    }

    /// <inheritdoc />
    public Task CompleteAsync(Guid useCaseId, Guid userGroupId, long lastRequestId, CancellationToken ct = default) =>
        _context.RightsPublicationRequests
            .Where(r => r.UseCaseId == useCaseId && r.UserGroupId == userGroupId && r.Id <= lastRequestId)
            .ExecuteDeleteAsync(ct);

    /// <inheritdoc />
    public async Task ReconcileAsync(
        IReadOnlyDictionary<ClassificationRightsKey, string?> onTopic, bool replace, TopicPosition position, CancellationToken ct = default)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(ct);
        _context.ChangeTracker.Clear();
        if (replace)
        {
            await _context.ClassificationRightsPublications.ExecuteDeleteAsync(ct);
            foreach (var chunk in onTopic.Where(e => e.Value is not null).Chunk(ReconcileChunk))
            {
                foreach (var (key, hash) in chunk)
                {
                    var publication = new ClassificationRightsPublication(key.UseCaseId, key.UserGroupId, key.ClassificationIdentifier);
                    publication.Published(hash!);
                    _context.ClassificationRightsPublications.Add(publication);
                }
                await _context.SaveChangesAsync(ct);
                _context.ChangeTracker.Clear();
            }
        }
        else if (onTopic.Count > 0)
        {
            await RecordPublishedAsync(onTopic.Select(e => (e.Key, e.Value)).ToList(), ct);
            _context.ChangeTracker.Clear();
        }

        if (replace || onTopic.Count > 0)
        {
            // Every pair is compared with the topic again: those with rights, and those the topic has rights of.
            var pairs = await _context.AccessRights.Select(r => new { r.UseCaseId, r.UserGroupId })
                .Union(_context.ClassificationRightsPublications.Select(p => new { p.UseCaseId, p.UserGroupId }))
                .ToListAsync(ct);
            _context.RightsPublicationRequests.AddRange(pairs.Select(p => new RightsPublicationRequest(p.UseCaseId, p.UserGroupId)));
        }

        if (await _context.TopicPositions.AnyAsync(p => p.Topic == position.Topic, ct))
            _context.TopicPositions.Update(position);
        else
            _context.TopicPositions.Add(position);
        await _context.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <inheritdoc />
    public Task SaveChangesAsync(CancellationToken ct = default) => _context.SaveChangesAsync(ct);
}
