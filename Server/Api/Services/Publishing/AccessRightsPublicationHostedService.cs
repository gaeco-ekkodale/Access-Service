// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Threading.Channels;
using Gaeco.Access.Api.Producer;
using Gaeco.Access.Contracts;
using Gaeco.Guideline.Projection;
using Gaeco.UseCase.Projection;

namespace Gaeco.Access.Api.Services.Publishing;

/// <summary>Wakes the publication up once a change of access rights, rules or user groups is committed.</summary>
public sealed class AccessRightsPublicationSignal
{
    // One pending wake-up is enough: the publication handles everything that is behind.
    private readonly Channel<bool> _channel = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    /// <summary>Requests a publication.</summary>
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

/// <summary>
/// Publishes on the Gaeco.Access.Contracts topics: the user groups (<see cref="UserGroupsPublisher"/>), then the
/// access rights (<see cref="AccessRightsPublisher"/>). A cycle runs at the start, on the
/// <see cref="AccessRightsPublicationSignal"/>, whenever a projection has caught up, and when a failure
/// is to be retried; an idle service does not publish.
/// </summary>
/// <remarks>
/// <para>
/// The transactional producers are initialized first, before and without the publishing locks, which
/// aborts a transaction a crashed instance left open; until then, <c>read_committed</c> readers cannot
/// read past it. If that fails, the first send initializes them.
/// </para>
/// <para>
/// The first cycle that gets a topic's lock compares the topic with the service's record of it (id and
/// end) and reads it back if they disagree; so does the first after a failure. Other cycles do not ask
/// the broker: a cycle with nothing to send makes no broker call, and a topic that changed shows in the
/// offsets of the next message sent, which the publishers check.
/// </para>
/// <para>
/// What is behind on the rights topic are the open <see cref="Domain.Models.RightsPublicationRequest"/>s,
/// written with every change. Whoever writes them raises the signal once they are committed. The
/// handlers of the guideline and use case projections write them in the projection's transaction; the
/// projection reports that it has caught up after the commit, which starts a cycle.
/// </para>
/// <para>
/// With several instances of the service, only one publishes a topic at a time (the publishing locks);
/// the others try again after <see cref="LockedRetryDelay"/>, so that a change they saved is not left
/// behind. The rights also wait while the <see cref="PublicationGate"/> is closed, checked again after
/// the same delay. A failed cycle is tried again after <see cref="RightsPublicationProgress.RetryDelay"/>
/// of its failures in a row, a failed pair when it is due (<see cref="RightsPublicationProgress.NextRetry"/>).
/// </para>
/// </remarks>
public class AccessRightsPublicationHostedService : BackgroundService
{
    /// <summary>The wait before trying again while another instance publishes or the publication gate is closed.</summary>
    public static readonly TimeSpan LockedRetryDelay = TimeSpan.FromSeconds(1);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IKafkaTransactions _transactions;
    private readonly AccessRightsPublicationSignal _signal;
    private readonly RightsPublicationProgress _progress;
    private readonly IGuidelineProjectionProgress _guidelines;
    private readonly IUseCaseProjectionProgress _useCases;
    private readonly ILogger<AccessRightsPublicationHostedService> _logger;

    // Whether the topic was compared with its record since the start or the last failure.
    private bool _groupsChecked;
    private bool _rightsChecked;

    /// <summary>Initializes a new instance of the <see cref="AccessRightsPublicationHostedService"/> class.</summary>
    /// <param name="scopeFactory">The factory for creating service scopes.</param>
    /// <param name="transactions">The transactional producers, initialized at start.</param>
    /// <param name="signal">The signal raised after a change.</param>
    /// <param name="progress">Which pairs wait after a failure.</param>
    /// <param name="guidelines">The progress of the guideline projection.</param>
    /// <param name="useCases">The progress of the use case projection.</param>
    /// <param name="logger">The logger.</param>
    public AccessRightsPublicationHostedService(
        IServiceScopeFactory scopeFactory,
        IKafkaTransactions transactions,
        AccessRightsPublicationSignal signal,
        RightsPublicationProgress progress,
        IGuidelineProjectionProgress guidelines,
        IUseCaseProjectionProgress useCases,
        ILogger<AccessRightsPublicationHostedService> logger)
    {
        _scopeFactory = scopeFactory;
        _transactions = transactions;
        _signal = signal;
        _progress = progress;
        _guidelines = guidelines;
        _useCases = useCases;
        _logger = logger;
    }

    /// <summary>How a part of a cycle ended.</summary>
    private enum Outcome
    {
        Done,

        /// <summary>Another instance publishes, or the publication gate is closed.</summary>
        Busy,

        Failed,
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Access rights publication started");
        _guidelines.Changed += OnGuidelinesChanged;
        _useCases.Changed += OnUseCasesChanged;
        try
        {
            await InitializeProducersAsync(stoppingToken);
            var failures = 0;
            while (!stoppingToken.IsCancellationRequested)
            {
                var started = DateTimeOffset.UtcNow;
                var groups = await PublishUserGroupsAsync(stoppingToken);
                var rights = await PublishRightsAsync(stoppingToken);
                failures = groups == Outcome.Failed || rights == Outcome.Failed ? failures + 1 : 0;

                var wait = failures > 0 ? RightsPublicationProgress.RetryDelay(failures)
                    : groups == Outcome.Busy || rights == Outcome.Busy ? LockedRetryDelay
                    : _progress.NextRetry(after: started) is { } next ? Max(next - DateTimeOffset.UtcNow, TimeSpan.Zero)
                    : Timeout.InfiniteTimeSpan;
                await _signal.WaitAsync(wait, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutdown.
        }
        finally
        {
            _guidelines.Changed -= OnGuidelinesChanged;
            _useCases.Changed -= OnUseCasesChanged;
        }
        _logger.LogInformation("Access rights publication stopped");
    }

    private void OnGuidelinesChanged(object? sender, EventArgs e)
    {
        if (_guidelines.Current.CaughtUp)
            _signal.Notify();
    }

    private void OnUseCasesChanged(object? sender, EventArgs e)
    {
        if (_useCases.Current.CaughtUp)
            _signal.Notify();
    }

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;

    /// <summary>Initializes both producers; on failure, the first send tries again.</summary>
    private async Task InitializeProducersAsync(CancellationToken ct)
    {
        foreach (var topic in new[] { AccessTopics.UserGroups, AccessTopics.ClassificationRights })
        {
            try
            {
                await _transactions.InitializeAsync(topic, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                _logger.LogWarning(ex, "Initializing the transactional producer of {Topic} failed; the first send tries again.", topic);
            }
        }
    }

    /// <summary>Publishes the user groups that changed; a failure is retried next cycle, which checks the topic first.</summary>
    private async Task<Outcome> PublishUserGroupsAsync(CancellationToken ct)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var ran = await scope.ServiceProvider.GetRequiredService<UserGroupsPublisher>().PublishAsync(!_groupsChecked, ct);
            _groupsChecked |= ran;
            return ran ? Outcome.Done : Outcome.Busy;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            _groupsChecked = false;
            _logger.LogError(ex, "Publishing the user groups failed; trying again next cycle.");
            return Outcome.Failed;
        }
    }

    /// <summary>
    /// Publishes every use case and user group with open requests that does not wait out a backoff; a
    /// failure makes the next cycle check the topic first.
    /// </summary>
    /// <returns>Done also if pairs failed: they wait out their own backoff.</returns>
    private async Task<Outcome> PublishRightsAsync(CancellationToken ct)
    {
        RightsPublicationResult? result;
        try
        {
            using var scope = _scopeFactory.CreateScope();
            result = await scope.ServiceProvider.GetRequiredService<AccessRightsPublisher>().PublishAsync(
                !_rightsChecked, pair => _progress.IsDue(pair.UseCaseId, pair.UserGroupId), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            _rightsChecked = false;
            _logger.LogError(ex, "Publishing the access rights failed; trying again next cycle.");
            return Outcome.Failed;
        }
        if (result is null)
            return Outcome.Busy;
        _rightsChecked = result.Failed.Count == 0;

        foreach (var pair in result.Published)
            _progress.Succeeded(pair.UseCaseId, pair.UserGroupId);
        foreach (var (pair, error) in result.Failed)
        {
            var (failures, delay) = _progress.Failed(pair.UseCaseId, pair.UserGroupId);
            _logger.LogError(error, "Publishing the rights of user group {UserGroupId} in use case {UseCaseId} failed ({Failures}x), next attempt in {Delay}.",
                pair.UserGroupId, pair.UseCaseId, failures, delay);
        }
        return Outcome.Done;
    }
}
