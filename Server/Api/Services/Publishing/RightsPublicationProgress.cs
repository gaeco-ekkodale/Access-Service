// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Api.DTOs;

namespace Gaeco.Access.Api.Services.Publishing;

/// <summary>The publication of the rights of one use case and user group.</summary>
/// <param name="UseCaseId">The id of the use case.</param>
/// <param name="UserGroupId">The id of the user group.</param>
/// <param name="Published">The classes published so far, one event each.</param>
/// <param name="Total">The classes whose rights differ from what the topic has.</param>
public sealed record PairPublication(Guid UseCaseId, Guid UserGroupId, int Published, int Total)
{
    /// <summary>The use case and user group as the progress hub names them: <c>useCaseId/userGroupId</c>.</summary>
    public string SubjectId => $"{UseCaseId}/{UserGroupId}";
}

/// <summary>
/// How far this instance of the service is with publishing the access rights: the transaction being sent, the
/// pair being prepared or sent, and the pairs that failed and wait before they are tried again. Which pairs are behind is in the
/// database (the open publication requests); this only adds what is happening to them right now.
/// </summary>
public sealed class RightsPublicationProgress
{
    /// <summary>The source the progress hub reports the publication under.</summary>
    public const string Source = "rights";

    /// <summary>The wait after the first failure in a row.</summary>
    public static readonly TimeSpan FirstRetryDelay = TimeSpan.FromSeconds(10);

    /// <summary>The longest wait before a failed pair or publication is tried again.</summary>
    public static readonly TimeSpan MaxRetryDelay = TimeSpan.FromMinutes(10);

    private readonly Lock _lock = new();

    // A failed pair waits longer after each failure in a row, so a broker outage or an event too large
    // to send does not resend the same rights every few seconds.
    private readonly Dictionary<(Guid UseCaseId, Guid UserGroupId), (int Failures, DateTimeOffset NextAttempt)> _retrying = [];
    private PairPublication? _current;
    private PairPublication? _last;
    private (Guid UseCaseId, Guid UserGroupId)? _preparing;
    private bool _batchOpen;
    private long _batchEvents;

    /// <summary>
    /// Raised after <see cref="Stream"/> changed, on the thread that changed it: a handler returns at
    /// once and does not throw.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>The pair being sent, or null between pairs.</summary>
    public PairPublication? Current
    {
        get
        {
            lock (_lock)
                return _current;
        }
    }

    /// <summary>A pair's rules are expanded into its rows and compared with the topic, before anything of it is sent.</summary>
    public void Preparing(Guid useCaseId, Guid userGroupId)
    {
        lock (_lock)
            _preparing = (useCaseId, userGroupId);
        OnChanged();
    }

    /// <summary>The pair being prepared is ready to send, or its preparation failed.</summary>
    public void Prepared()
    {
        lock (_lock)
            _preparing = null;
        OnChanged();
    }

    /// <summary>
    /// A pair starts sending <paramref name="total"/> classes in the open transaction, which has
    /// <paramref name="batchEvents"/> events acknowledged so far.
    /// </summary>
    public void Begin(Guid useCaseId, Guid userGroupId, int total, long batchEvents)
    {
        lock (_lock)
        {
            _current = new PairPublication(useCaseId, userGroupId, 0, total);
            _batchOpen = true;
            _batchEvents = batchEvents;
        }
        OnChanged();
    }

    /// <summary>One more class of the current pair, and so one more event of the transaction, is acknowledged.</summary>
    public void Advance()
    {
        lock (_lock)
        {
            if (_current is not null)
                _current = _current with { Published = _current.Published + 1 };
            if (_batchOpen)
                _batchEvents++;
        }
        OnChanged();
    }

    /// <summary>The transaction is committed or aborted.</summary>
    public void EndBatch()
    {
        lock (_lock)
        {
            _batchOpen = false;
            _batchEvents = 0;
        }
        OnChanged();
    }

    /// <summary>The current pair is done or failed; the hub keeps reporting it as the last one.</summary>
    public void End()
    {
        lock (_lock)
        {
            if (_current is not null)
                _last = _current;
            _current = null;
        }
        OnChanged();
    }

    /// <summary>Whether a pair may be published now, i.e. does not wait after a failure.</summary>
    public bool IsDue(Guid useCaseId, Guid userGroupId)
    {
        lock (_lock)
            return !_retrying.TryGetValue((useCaseId, userGroupId), out var retry) || retry.NextAttempt <= DateTimeOffset.UtcNow;
    }

    /// <summary>
    /// When the first pair that was not due at <paramref name="after"/>, e.g. the start of a publication,
    /// is due; null if none. A pair due by then was in that publication, or has no open requests left.
    /// </summary>
    public DateTimeOffset? NextRetry(DateTimeOffset after)
    {
        lock (_lock)
        {
            var waiting = _retrying.Values.Where(r => r.NextAttempt > after).ToList();
            return waiting.Count == 0 ? null : waiting.Min(r => r.NextAttempt);
        }
    }

    /// <summary>
    /// The wait after <paramref name="failures"/> failures in a row: <see cref="FirstRetryDelay"/>,
    /// doubled with each further failure up to <see cref="MaxRetryDelay"/>.
    /// </summary>
    public static TimeSpan RetryDelay(int failures) =>
        TimeSpan.FromTicks(Math.Min(MaxRetryDelay.Ticks, FirstRetryDelay.Ticks << Math.Min(failures - 1, 10)));

    /// <summary>A pair failed. It waits <see cref="RetryDelay"/> before it is tried again.</summary>
    /// <returns>The failures in a row and the wait before the next attempt.</returns>
    public (int Failures, TimeSpan Delay) Failed(Guid useCaseId, Guid userGroupId)
    {
        int failures;
        TimeSpan delay;
        lock (_lock)
        {
            var key = (useCaseId, userGroupId);
            failures = _retrying.GetValueOrDefault(key).Failures + 1;
            delay = RetryDelay(failures);
            _retrying[key] = (failures, DateTimeOffset.UtcNow + delay);
        }
        OnChanged();
        return (failures, delay);
    }

    /// <summary>A pair was published.</summary>
    public void Succeeded(Guid useCaseId, Guid userGroupId)
    {
        bool removed;
        lock (_lock)
            removed = _retrying.Remove((useCaseId, userGroupId));
        if (removed)
            OnChanged();
    }

    /// <summary>
    /// The publication as a stream of the progress hub: the classes of the current pair still to send
    /// and sent, or, between pairs, the size of the last one; the pair being prepared as subject; retrying
    /// while a pair waits after a failure; the open transaction with its events acknowledged so far, also
    /// between its pairs.
    /// </summary>
    public ConsumptionProgressDTO Stream()
    {
        lock (_lock)
        {
            var shown = _current ?? _last;
            return new ConsumptionProgressDTO(
                Source,
                _current is null ? 0 : _current.Total - _current.Published,
                shown?.Published ?? 0,
                _preparing is { } preparing ? $"{preparing.UseCaseId}/{preparing.UserGroupId}" : shown?.SubjectId,
                _retrying.Count > 0,
                BatchOpen: _batchOpen,
                BatchEvents: _batchEvents,
                Preparing: _preparing is not null);
        }
    }

    private void OnChanged() => Changed?.Invoke(this, EventArgs.Empty);
}
