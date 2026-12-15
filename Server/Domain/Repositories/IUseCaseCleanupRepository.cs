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

/// <summary>The rules and access rights removed of a use case.</summary>
/// <param name="Rules">The rules removed.</param>
/// <param name="Rights">The access rights removed.</param>
public sealed record UseCaseRemoval(int Rules, int Rights);

/// <summary>What <see cref="IUseCaseCleanupRepository.TrackUnknownAsync"/> changed.</summary>
/// <param name="Added">Use cases newly recorded as unknown.</param>
/// <param name="Dropped">Unknown use cases no longer recorded: the projection holds them, or they have no rules or rights left.</param>
/// <param name="Deleted">Unknown use cases past the grace period, now deleted.</param>
/// <param name="NextDeadline">The time until the earliest unknown use case left is past the grace period; null if none is left.</param>
public sealed record UnknownUseCases(int Added, int Dropped, int Deleted, TimeSpan? NextDeadline);

/// <summary>
/// Removes the rules and access rights of deleted use cases (<see cref="UseCaseCleanup"/>): the rules in
/// the projection's transaction, the rights, up to hundreds of thousands per use case, in the background
/// in chunks.
/// </summary>
public interface IUseCaseCleanupRepository
{
    /// <summary>
    /// Removes the rules of a deleted use case and records it as deleted, so its access rights are
    /// removed in the background. Opens no transaction of its own, so it joins the projection's.
    /// </summary>
    /// <param name="useCaseId">The deleted use case.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The rules removed.</returns>
    Task<int> MarkDeletedAsync(Guid useCaseId, CancellationToken cancellationToken = default);

    /// <summary>
    /// For a use case the projection holds again: removes what is left of its rules and access rights if
    /// it was deleted, and its record. Opens no transaction of its own, so it joins the projection's.
    /// </summary>
    /// <param name="useCaseId">The use case created (again).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>What was removed; null if the use case was not recorded as deleted.</returns>
    Task<UseCaseRemoval?> ForgetAsync(Guid useCaseId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Records the use cases with rules or access rights the projection does not hold as unknown, drops
    /// unknown ones the projection holds or without rules and rights, and records those unknown for at
    /// least <paramref name="grace"/> as deleted. Call only while the use case projection is caught up.
    /// </summary>
    /// <param name="grace">How long a use case stays unknown before it counts as deleted.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<UnknownUseCases> TrackUnknownAsync(TimeSpan grace, CancellationToken cancellationToken = default);

    /// <summary>The deleted use cases the projection does not hold that have rules or access rights left.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<IReadOnlyList<Guid>> GetPendingAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Requests the publication of the pairs of a deleted use case still on the topic, then removes its
    /// rules and access rights in chunks, each in its own transaction; stops if the projection holds the
    /// use case again.
    /// </summary>
    /// <param name="useCaseId">The deleted use case.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>What was removed.</returns>
    Task<UseCaseRemoval> RemoveAsync(Guid useCaseId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Takes the lock of the cleanup, which one instance of the service at a time can hold; null if
    /// another one holds it. Disposing the result releases it.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<IAsyncDisposable?> TryLockAsync(CancellationToken cancellationToken = default);
}
