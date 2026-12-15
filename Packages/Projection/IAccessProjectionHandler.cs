// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Contracts;

namespace Gaeco.Access.Projection;

/// <summary>
/// A service-specific reaction to projection changes, e.g. rebuilding a table of visible properties.
/// Register implementations with
/// <see cref="AccessProjectionServiceCollectionExtensions.AddAccessProjectionHandler{THandler}"/>.
/// </summary>
/// <remarks>
/// <para>
/// Called once per topic and applied batch with what it changed, so a call holds either rights or user
/// groups: of each key only the last message of the batch counts, compared with what was stored before
/// it, so an unchanged upsert or a tombstone of a key not stored raises nothing, and a batch without
/// changes raises no call.
/// </para>
/// <para>
/// A rebuild raises no call while it reads. At its end it reports, per key, the net change against the
/// state before the rebuild, up to 1000 keys per call, in key order.
/// </para>
/// <para>
/// Handlers are scoped and run after the batch is saved, in its scope and transaction: queries through
/// the injected DbContext see the projection as the batch leaves it, and what a handler changes
/// through it is saved after the last handler and commits with the batch and its read position, or
/// not at all. A handler that throws rolls the batch back; the reader restarts and applies it again.
/// Side effects outside the database can therefore happen again and have to be idempotent.
/// </para>
/// </remarks>
public interface IAccessProjectionHandler
{
    /// <summary>A batch changed the projection.</summary>
    /// <param name="changes">What changed, each list in message order; the order between the lists is not kept.</param>
    /// <param name="cancellationToken">Cancelled on shutdown.</param>
    Task OnBatchAppliedAsync(AccessChanges changes, CancellationToken cancellationToken);

    /// <summary>
    /// The reader is at the end of a topic: the projection holds every publication the topic shows
    /// a reader, none of them in part.
    /// </summary>
    /// <remarks>
    /// Called each time the reader reaches the end, also after a start and at the end of a rebuild, so
    /// more than once for the same state. Runs after the last batch is saved, in a scope and
    /// transaction of its own; what a handler changes through the DbContext is saved after the last
    /// handler. A handler that throws restarts the reader, which calls again.
    /// </remarks>
    /// <param name="topic">The topic the reader is at the end of.</param>
    /// <param name="cancellationToken">Cancelled on shutdown.</param>
    Task OnCaughtUpAsync(string topic, CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>
/// What one batch of one topic changed. Passed to <see cref="IAccessProjectionHandler.OnBatchAppliedAsync"/>;
/// it holds either rights or user groups.
/// </summary>
public sealed record AccessChanges
{
    /// <summary>The rights created or replaced by a <see cref="ClassificationRightsUpserted"/> with other content.</summary>
    public IReadOnlyList<ClassificationRightsUpsertedChange> UpsertedClassificationRights { get; init; } = [];

    /// <summary>
    /// The rights removed: by a tombstone, by an upsert with no known right left, or because a rebuild
    /// did not find them on the topic.
    /// </summary>
    public IReadOnlyList<ClassificationRightsDeletedChange> DeletedClassificationRights { get; init; } = [];

    /// <summary>The user groups created, renamed or moved.</summary>
    public IReadOnlyList<UserGroupUpsertedChange> UpsertedUserGroups { get; init; } = [];

    /// <summary>
    /// The user groups deleted: by a tombstone, or because a rebuild did not find them on the topic.
    /// Their rights are removed by their own tombstones.
    /// </summary>
    public IReadOnlyList<UserGroupDeletedChange> DeletedUserGroups { get; init; } = [];

    internal bool IsEmpty =>
        UpsertedClassificationRights.Count == 0 && DeletedClassificationRights.Count == 0
        && UpsertedUserGroups.Count == 0 && DeletedUserGroups.Count == 0;
}

/// <summary>The rights of a user group on a classification within a use case were created or replaced.</summary>
public sealed record ClassificationRightsUpsertedChange
{
    /// <summary>The UseCaseService id of the use case.</summary>
    public required Guid UseCaseId { get; init; }

    /// <summary>The Keycloak id of the user group.</summary>
    public required Guid UserGroupId { get; init; }

    /// <summary>The identifier of the classification.</summary>
    public required string ClassificationIdentifier { get; init; }

    /// <summary>True when the projection held no rights for the use case, user group and classification.</summary>
    public bool IsNew { get; init; }

    /// <summary>The rights as projected: one per property, known rights only, ordered by property identifier.</summary>
    public required IReadOnlyList<PropertyAccessRight> Properties { get; init; }
}

/// <summary>The rights of a user group on a classification within a use case were removed.</summary>
public sealed record ClassificationRightsDeletedChange
{
    /// <summary>The UseCaseService id of the use case.</summary>
    public required Guid UseCaseId { get; init; }

    /// <summary>The Keycloak id of the user group.</summary>
    public required Guid UserGroupId { get; init; }

    /// <summary>The identifier of the classification.</summary>
    public required string ClassificationIdentifier { get; init; }
}

/// <summary>A user group was created or changed.</summary>
public sealed record UserGroupUpsertedChange
{
    /// <summary>The Keycloak id of the user group.</summary>
    public required Guid UserGroupId { get; init; }

    /// <summary>The name of the group; the path if the group has no name.</summary>
    public required string Name { get; init; }

    /// <summary>The full path of the group.</summary>
    public required string Path { get; init; }

    /// <summary>True when the projection did not hold the group.</summary>
    public bool IsNew { get; init; }
}

/// <summary>A user group was deleted.</summary>
public sealed record UserGroupDeletedChange
{
    /// <summary>The Keycloak id of the user group.</summary>
    public required Guid UserGroupId { get; init; }
}
