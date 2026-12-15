// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Diagnostics;
using System.Threading.Channels;
using Gaeco.Access.Api.Services.Publishing;
using Gaeco.Access.Domain.Repositories;
using Gaeco.UseCase.Projection;

namespace Gaeco.Access.Api.Services;

/// <summary>
/// Wakes the cleanup up: when the use case projection has caught up, and after rules or rights were
/// saved for a use case the projection does not hold.
/// </summary>
public sealed class UseCaseCleanupSignal
{
    private readonly Channel<bool> _channel = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    /// <summary>Requests a cleanup.</summary>
    public void Notify() => _channel.Writer.TryWrite(true);

    /// <summary>Waits for a request or until <paramref name="timeout"/> has passed.</summary>
    /// <param name="timeout">The longest time to wait; <see cref="Timeout.InfiniteTimeSpan"/> to wait for a request only.</param>
    /// <param name="ct">A cancellation token to stop waiting.</param>
    /// <returns>True if a request ended the wait.</returns>
    public async Task<bool> WaitAsync(TimeSpan timeout, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            return await _channel.Reader.ReadAsync(cts.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return false;
        }
    }
}

/// <summary>What a round of <see cref="UseCaseCleanupHostedService"/> did.</summary>
/// <param name="Removed">The use cases whose rules or rights were removed.</param>
/// <param name="NextDeadline">
/// The time until the next unknown use case is past <see cref="UseCaseCleanupHostedService.UnknownGrace"/>;
/// null if none is tracked, or if the projection is not caught up, so nothing was tracked.
/// </param>
public sealed record UseCaseCleanupRound(int Removed, TimeSpan? NextDeadline);

/// <summary>
/// Removes the rules and access rights of deleted use cases in the background, in chunks
/// (<see cref="IUseCaseCleanupRepository"/>). A round runs at the start, on the
/// <see cref="UseCaseCleanupSignal"/>, and when the next unknown use case is past
/// <see cref="UnknownGrace"/>; an idle service does not clean up.
/// </summary>
/// <remarks>
/// <para>
/// A use case is deleted when the use case projection applied its deletion, or when it has rules or
/// rights but the projection has lacked it for <see cref="UnknownGrace"/>, checked only while the
/// projection is caught up and not rebuilding: on a cold start, during a rebuild, or for rules saved
/// right after the use case was created, before its event arrived, nothing is taken for deleted. The
/// projection applies a deletion in its transaction and reports that it has caught up after the
/// commit, which starts a round.
/// </para>
/// <para>
/// Every chunk commits on its own and checks that the projection still lacks the use case, so a crash
/// or a use case created again in between leaves nothing wrong; the next round goes on. Removing a use
/// case requests the publication of its rights still on the topic and wakes the publication up. One
/// instance of the service cleans up at a time; while another one does, this one tries again after
/// <see cref="LockedRetryDelay"/>. A failed round is tried again after <see cref="FirstRetryDelay"/>,
/// doubled with each failure in a row up to <see cref="MaxRetryDelay"/>.
/// </para>
/// </remarks>
public sealed class UseCaseCleanupHostedService : BackgroundService
{
    /// <summary>How long a use case with rules or rights may be unknown to the caught-up projection before it counts as deleted.</summary>
    public static readonly TimeSpan UnknownGrace = TimeSpan.FromMinutes(5);

    /// <summary>The wait before trying again while another instance cleans up.</summary>
    public static readonly TimeSpan LockedRetryDelay = TimeSpan.FromSeconds(1);

    /// <summary>The wait after the first failed round in a row.</summary>
    public static readonly TimeSpan FirstRetryDelay = TimeSpan.FromSeconds(10);

    /// <summary>The longest wait after failed rounds.</summary>
    public static readonly TimeSpan MaxRetryDelay = TimeSpan.FromMinutes(5);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly UseCaseCleanupSignal _signal;
    private readonly AccessRightsPublicationSignal _publication;
    private readonly IUseCaseProjectionProgress _useCases;
    private readonly ILogger<UseCaseCleanupHostedService> _logger;

    /// <summary>Initializes a new instance of the <see cref="UseCaseCleanupHostedService"/> class.</summary>
    /// <param name="scopeFactory">The factory for creating service scopes.</param>
    /// <param name="signal">The signal that starts a round.</param>
    /// <param name="publication">Wakes the publication up after a removal.</param>
    /// <param name="useCases">The progress of the use case projection.</param>
    /// <param name="logger">The logger.</param>
    public UseCaseCleanupHostedService(
        IServiceScopeFactory scopeFactory,
        UseCaseCleanupSignal signal,
        AccessRightsPublicationSignal publication,
        IUseCaseProjectionProgress useCases,
        ILogger<UseCaseCleanupHostedService> logger)
    {
        _scopeFactory = scopeFactory;
        _signal = signal;
        _publication = publication;
        _useCases = useCases;
        _logger = logger;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _useCases.Changed += OnUseCasesChanged;
        try
        {
            var failures = 0;
            while (!stoppingToken.IsCancellationRequested)
            {
                TimeSpan wait;
                try
                {
                    var round = await CleanUpAsync(stoppingToken);
                    failures = 0;
                    wait = round is null ? LockedRetryDelay
                        : round.NextDeadline is { } deadline ? (deadline > TimeSpan.Zero ? deadline : TimeSpan.Zero)
                        : Timeout.InfiniteTimeSpan;
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
                {
                    failures++;
                    wait = TimeSpan.FromTicks(Math.Min(MaxRetryDelay.Ticks, FirstRetryDelay.Ticks << Math.Min(failures - 1, 10)));
                    _logger.LogError(ex, "Removing the rights of deleted use cases failed ({Failures}x); trying again in {Delay}.", failures, wait);
                }
                await _signal.WaitAsync(wait, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutdown.
        }
        finally
        {
            _useCases.Changed -= OnUseCasesChanged;
        }
    }

    private void OnUseCasesChanged(object? sender, EventArgs e)
    {
        var progress = _useCases.Current;
        if (progress.CaughtUp && !progress.Rebuilding)
            _signal.Notify();
    }

    /// <summary>One round: tracks the unknown use cases if the projection is caught up, then removes what is left of the deleted ones.</summary>
    /// <returns>What the round did; null if another instance cleans up.</returns>
    public async Task<UseCaseCleanupRound?> CleanUpAsync(CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var cleanup = scope.ServiceProvider.GetRequiredService<IUseCaseCleanupRepository>();
        await using var cleanupLock = await cleanup.TryLockAsync(ct);
        if (cleanupLock is null)
            return null;

        TimeSpan? nextDeadline = null;
        var progress = _useCases.Current;
        if (progress.CaughtUp && !progress.Rebuilding)
        {
            var unknown = await cleanup.TrackUnknownAsync(UnknownGrace, ct);
            nextDeadline = unknown.NextDeadline;
            if (unknown.Added + unknown.Dropped + unknown.Deleted > 0)
            {
                _logger.LogInformation(
                    "Use cases unknown to the use case projection with rules or rights: {Added} new, {Dropped} no longer, {Deleted} unknown for {Grace} and taken for deleted.",
                    unknown.Added, unknown.Dropped, unknown.Deleted, UnknownGrace);
            }
        }

        var pending = await cleanup.GetPendingAsync(ct);
        foreach (var useCaseId in pending)
        {
            var started = Stopwatch.GetTimestamp();
            var removed = await cleanup.RemoveAsync(useCaseId, ct);
            _publication.Notify();
            _logger.LogInformation("Removed {Rules} rules and {Rights} access rights of deleted use case {UseCaseId} in {Elapsed}.",
                removed.Rules, removed.Rights, useCaseId, Stopwatch.GetElapsedTime(started));
        }
        return new UseCaseCleanupRound(pending.Count, nextDeadline);
    }
}
