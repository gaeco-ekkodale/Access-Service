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

namespace Gaeco.Access.Domain.Repositories;

/// <summary>A use case and user group whose rights have to be published.</summary>
/// <param name="UseCaseId">The id of the use case.</param>
/// <param name="UserGroupId">The id of the user group.</param>
/// <param name="LastRequestId">The highest <see cref="RightsPublicationRequest.Id"/> of the pair.</param>
public sealed record PendingRightsPublication(Guid UseCaseId, Guid UserGroupId, long LastRequestId);

/// <summary>The key of the events of one use case, user group and classification on the rights topic.</summary>
/// <param name="UseCaseId">The id of the use case.</param>
/// <param name="UserGroupId">The id of the user group.</param>
/// <param name="ClassificationIdentifier">The identifier of the classification.</param>
public readonly record struct ClassificationRightsKey(Guid UseCaseId, Guid UserGroupId, string ClassificationIdentifier);

/// <summary>An access right as published: a classification property and the right it grants.</summary>
/// <param name="ClassificationIdentifier">The identifier of the classification.</param>
/// <param name="PropertyIdentifier">The identifier of the property.</param>
/// <param name="Right">The right; never <see cref="Models.Enums.PropertyRight.None"/>.</param>
public readonly record struct GrantedRight(string ClassificationIdentifier, string PropertyIdentifier, Models.Enums.PropertyRight Right);

/// <summary>The publication state of the access rights on the Gaeco.Access.Contracts rights topic.</summary>
public interface IRightsPublicationRepository
{
    /// <summary>
    /// Takes the lock of the rights publication, which only one publication at a time, of any instance
    /// of the service, can hold; null if another one holds it. Disposing the result releases it.
    /// </summary>
    /// <param name="ct">A cancellation token.</param>
    Task<IAsyncDisposable?> TryLockPublishingAsync(CancellationToken ct = default);

    /// <summary>The record of <paramref name="topic"/>, tracked, or null if nothing was published to it.</summary>
    /// <param name="topic">The name of the topic.</param>
    /// <param name="ct">A cancellation token.</param>
    Task<TopicPosition?> GetPositionAsync(string topic, CancellationToken ct = default);

    /// <summary>Adds the record of a topic, saved with <see cref="SaveChangesAsync"/>.</summary>
    /// <param name="position">The record.</param>
    void Add(TopicPosition position);

    /// <summary>The pairs with open requests, oldest request first.</summary>
    /// <param name="ct">A cancellation token.</param>
    Task<IReadOnlyList<PendingRightsPublication>> GetPendingAsync(CancellationToken ct = default);

    /// <summary>The classifications on which a use case and user group have a right that grants something, active or not.</summary>
    /// <param name="useCaseId">The id of the use case.</param>
    /// <param name="userGroupId">The id of the user group.</param>
    /// <param name="ct">A cancellation token.</param>
    Task<List<string>> GetRightClassificationsAsync(Guid useCaseId, Guid userGroupId, CancellationToken ct = default);

    /// <summary>
    /// The active access rights of a use case and user group on the given classifications that grant
    /// something, untracked: those whose use case and classification property the projections hold.
    /// Orphaned rights are left out, so publishing them deletes them on the topic until their use case
    /// or property returns.
    /// </summary>
    /// <param name="useCaseId">The id of the use case.</param>
    /// <param name="userGroupId">The id of the user group.</param>
    /// <param name="classificationIds">The classifications.</param>
    /// <param name="ct">A cancellation token.</param>
    Task<List<GrantedRight>> GetRightsAsync(Guid useCaseId, Guid userGroupId, IReadOnlyCollection<string> classificationIds, CancellationToken ct = default);

    /// <summary>The hash of what was published for a use case and user group, untracked, by classification identifier.</summary>
    /// <param name="useCaseId">The id of the use case.</param>
    /// <param name="userGroupId">The id of the user group.</param>
    /// <param name="ct">A cancellation token.</param>
    Task<Dictionary<string, string>> GetPublishedHashesAsync(Guid useCaseId, Guid userGroupId, CancellationToken ct = default);

    /// <summary>What was published for a use case and user group, tracked, by classification identifier.</summary>
    /// <param name="useCaseId">The id of the use case.</param>
    /// <param name="userGroupId">The id of the user group.</param>
    /// <param name="ct">A cancellation token.</param>
    Task<Dictionary<string, ClassificationRightsPublication>> GetPublicationsAsync(Guid useCaseId, Guid userGroupId, CancellationToken ct = default);

    /// <summary>Adds a publication record, saved with <see cref="SaveChangesAsync"/>.</summary>
    /// <param name="publication">The record.</param>
    void Add(ClassificationRightsPublication publication);

    /// <summary>Removes a publication record, saved with <see cref="SaveChangesAsync"/>.</summary>
    /// <param name="publication">The record.</param>
    void Remove(ClassificationRightsPublication publication);

    /// <summary>Stops tracking saved publication records, so the change tracker stays small over many pairs.</summary>
    /// <param name="publications">The records.</param>
    void Forget(IEnumerable<ClassificationRightsPublication> publications);

    /// <summary>
    /// Records what a committed transaction published and saves it with the other tracked changes, one use
    /// case and user group at a time: the hash of every key upserted, the removal of every key deleted
    /// (a null hash). The last change of a key counts.
    /// </summary>
    /// <param name="published">The changes, in the order they were sent.</param>
    /// <param name="ct">A cancellation token.</param>
    Task RecordPublishedAsync(IReadOnlyList<(ClassificationRightsKey Key, string? Hash)> published, CancellationToken ct = default);

    /// <summary>Deletes the requests of a pair up to <paramref name="lastRequestId"/>; later ones stay pending.</summary>
    /// <param name="useCaseId">The id of the use case.</param>
    /// <param name="userGroupId">The id of the user group.</param>
    /// <param name="lastRequestId">The highest request id the publication covered.</param>
    /// <param name="ct">A cancellation token.</param>
    Task CompleteAsync(Guid useCaseId, Guid userGroupId, long lastRequestId, CancellationToken ct = default);

    /// <summary>
    /// Makes the publication state what the topic holds, in one transaction, and saves
    /// <paramref name="position"/>. With <paramref name="replace"/> every publication record is replaced
    /// by <paramref name="onTopic"/>; otherwise only its keys change (a null hash removes the record).
    /// Every use case and user group with rights or a record is requested again, unless nothing
    /// changed on the topic (an empty <paramref name="onTopic"/> without <paramref name="replace"/>).
    /// </summary>
    /// <param name="onTopic">The hash of the last message of each key read, null for a tombstone.</param>
    /// <param name="replace">Whether the whole topic was read.</param>
    /// <param name="position">The record of the topic, as read back; tracked or added.</param>
    /// <param name="ct">A cancellation token.</param>
    Task ReconcileAsync(IReadOnlyDictionary<ClassificationRightsKey, string?> onTopic, bool replace, TopicPosition position, CancellationToken ct = default);

    /// <summary>Saves the tracked changes.</summary>
    /// <param name="ct">A cancellation token.</param>
    Task SaveChangesAsync(CancellationToken ct = default);
}
