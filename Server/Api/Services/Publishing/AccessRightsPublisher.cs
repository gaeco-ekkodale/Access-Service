// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Api.Options;
using Gaeco.Access.Api.Producer;
using Gaeco.Access.Domain.Models;
using Gaeco.Access.Domain.Repositories;
using Gaeco.Access.Contracts;
using Microsoft.Extensions.Options;

namespace Gaeco.Access.Api.Services.Publishing;

/// <summary>What a call of <see cref="AccessRightsPublisher.PublishAsync"/> did.</summary>
/// <param name="Published">The pairs published in a committed transaction, their requests closed.</param>
/// <param name="Failed">The pairs whose publication failed, with the error; their requests stay open.</param>
public sealed record RightsPublicationResult(
    IReadOnlyList<PendingRightsPublication> Published,
    IReadOnlyList<(PendingRightsPublication Pair, Exception Error)> Failed);

/// <summary>
/// Brings the compacted Gaeco.Access.Contracts rights topic up to date with the active access rights: a
/// <see cref="ClassificationRightsUpserted"/> per classification whose rights changed and a tombstone
/// per classification without active rights any more, everything of one call in one Kafka transaction.
/// </summary>
/// <remarks>
/// <para>
/// Active are the rights whose use case and classification property the guideline and use case
/// projections hold (<see cref="IRightsPublicationRepository.GetRightsAsync"/>). A call waits while the
/// <see cref="PublicationGate"/> is closed.
/// </para>
/// <para>One call, under the rights publishing lock:</para>
/// <list type="number">
/// <item>Create the topic if it is missing and set its settings back if they drifted.</item>
/// <item>
/// Compare the topic (id, end) with the <see cref="TopicPosition"/>. The same topic grown since is read
/// from the recorded end (e.g. an aborted transaction, which leaves nothing, or messages the database
/// does not know of after a restore); otherwise, or without a record, the whole topic is read. What
/// the committed messages say becomes the publication state; if anything was read, every use case and
/// user group is requested again, so the diff sends the corrections and tombstones.
/// </item>
/// <item>
/// Publish every use case and user group with open requests in one transaction: what differs from
/// the publication state. Only once it is committed are the sent keys recorded and the requests closed.
/// </item>
/// </list>
/// <para>
/// A send that fails aborts the transaction: nothing of it is recorded, and the other pairs go again
/// in a new transaction. The failed pair keeps its requests and is retried later. An acknowledged
/// offset the record does not allow (the topic lost messages meanwhile) aborts and reconciles at once.
/// A crash leaves the transaction open; the next start of the producer aborts it.
/// </para>
/// <para>
/// A commit the broker reports as retriable is committed again (<see cref="IKafkaTransaction.CommitAsync"/>).
/// One the broker requires to be aborted is aborted and all its pairs go again in a new transaction,
/// up to <see cref="MaxCommitAborts"/> times; then they fail. If the outcome of a transaction is unknown
/// (the producer failed fatally, or an abort failed), nothing is recorded and the call fails: the next
/// call compares the topic with the record first.
/// </para>
/// <para>
/// Up to <see cref="MaxInFlightMessages"/> messages are in flight at once. The rights of a pair are read
/// and compared <see cref="Chunk"/> classes at a time, keeping only the identifiers of those that
/// differ; those are read again, as many at a time, to be sent.
/// </para>
/// </remarks>
public class AccessRightsPublisher
{
    /// <summary>The most messages sent but not yet acknowledged.</summary>
    public const int MaxInFlightMessages = 64;

    /// <summary>The classes whose rights are read and encoded together.</summary>
    internal const int Chunk = 100;

    /// <summary>The reconciles one call does at most when the topic keeps changing under it.</summary>
    private const int MaxReconciles = 3;

    /// <summary>The transactions one call sends again after the broker required their commit to be aborted.</summary>
    internal const int MaxCommitAborts = 3;

    private const string Topic = AccessTopics.ClassificationRights;

    private readonly IRightsPublicationRepository _publications;
    private readonly IAccessRulesRepository _rules;
    private readonly IKafkaTransactions _transactions;
    private readonly ITopicAdmin _topics;
    private readonly ITopicReader _reader;
    private readonly PublicationGate _gate;
    private readonly RightsPublicationProgress _progress;
    private readonly string _source;
    private readonly ILogger<AccessRightsPublisher> _logger;

    /// <summary>Initializes a new instance of the <see cref="AccessRightsPublisher"/> class.</summary>
    /// <param name="publications">The repository for the publication state.</param>
    /// <param name="rules">Expands the rules of a pair into its rows before they are sent.</param>
    /// <param name="transactions">The transactional producers.</param>
    /// <param name="topics">Creates the topic and reads its id and end.</param>
    /// <param name="reader">Reads the topic back.</param>
    /// <param name="gate">Whether the projections allow publishing.</param>
    /// <param name="progress">Where the publication reports how far it is.</param>
    /// <param name="kafka">The Kafka options, for the service's id on the topic.</param>
    /// <param name="logger">The logger.</param>
    public AccessRightsPublisher(
        IRightsPublicationRepository publications,
        IAccessRulesRepository rules,
        IKafkaTransactions transactions,
        ITopicAdmin topics,
        ITopicReader reader,
        PublicationGate gate,
        RightsPublicationProgress progress,
        IOptions<KafkaOptions> kafka,
        ILogger<AccessRightsPublisher> logger)
    {
        _publications = publications;
        _rules = rules;
        _transactions = transactions;
        _topics = topics;
        _reader = reader;
        _gate = gate;
        _progress = progress;
        _source = kafka.Value.AppId;
        _logger = logger;
    }

    /// <summary>Publishes what changed of the rights of every use case and user group with open requests, in one transaction.</summary>
    /// <param name="checkTopic">Whether to compare the topic with the record first, as at the start.</param>
    /// <param name="isDue">Whether a pair is published in this call, e.g. not while it waits out a backoff; null for all.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>
    /// What the call did; null, with nothing done, if the <see cref="PublicationGate"/> is closed or
    /// another publication of the rights holds the lock.
    /// </returns>
    /// <exception cref="InvalidOperationException">The topic keeps changing while it is written, or has more than one partition.</exception>
    /// <exception cref="TransactionOutcomeUnknownException">Whether a transaction committed is unknown; nothing of it is recorded.</exception>
    public async Task<RightsPublicationResult?> PublishAsync(bool checkTopic, Func<PendingRightsPublication, bool>? isDue = null, CancellationToken ct = default)
    {
        var closed = _gate.Closed();
        if (closed is not null)
        {
            _logger.LogDebug("Not publishing the access rights yet: {Reason}.", closed);
            return null;
        }

        await using var publishingLock = await _publications.TryLockPublishingAsync(ct);
        if (publishingLock is null)
        {
            _logger.LogDebug("Another publication of the access rights is running; skipping this one.");
            return null;
        }

        var position = await _publications.GetPositionAsync(Topic, ct);
        TopicState? topic = null;
        string? reason = null;
        if (checkTopic || position is null)
        {
            // Aborts a transaction a crashed instance left open, so the end is read behind its marker.
            await _transactions.InitializeAsync(Topic, ct);
            topic = await _topics.EnsureTopicAsync(Topic, ct);
            reason = position is null ? "nothing is recorded of it yet" : position.Disagreement(topic.TopicId, topic.HighWatermark);
        }
        var published = new List<PendingRightsPublication>();
        var failed = new List<(PendingRightsPublication Pair, Exception Error)>();

        for (int reconciles = 0, commitAborts = 0; ; )
        {
            if (reason is not null)
            {
                if (++reconciles > MaxReconciles)
                    throw new InvalidOperationException($"Topic {Topic} keeps changing while it is written: {reason}.");
                // After a diverged or failed batch, whose transaction is aborted by now.
                topic ??= await _topics.EnsureTopicAsync(Topic, ct);
                position = await ReconcileAsync(position, topic, reason, ct);
            }

            var batch = new Batch(position!);
            try
            {
                var queue = new Queue<PendingRightsPublication>((await _publications.GetPendingAsync(ct))
                    .Where(pair => isDue?.Invoke(pair) != false && !failed.Any(f => f.Pair == pair)));
                while (queue.TryDequeue(out var pair))
                {
                    PairChanges changes;
                    _progress.Preparing(pair.UseCaseId, pair.UserGroupId);
                    try
                    {
                        changes = await PrepareAsync(pair, ct);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                    {
                        // Nothing of the pair was sent; the transaction goes on.
                        failed.Add((pair, ex));
                        continue;
                    }
                    finally
                    {
                        _progress.Prepared();
                    }

                    try
                    {
                        await SendAsync(batch, changes, ct);
                        batch.Pairs.Add(pair);
                    }
                    catch (Exception ex) when (ex is not TopicDivergedException and not TransactionOutcomeUnknownException
                        && (ex is not OperationCanceledException || !ct.IsCancellationRequested))
                    {
                        // The aborted transaction leaves messages and a marker the record does not know;
                        // the tail is read back and the other pairs go again in a new transaction.
                        failed.Add((pair, ex));
                        throw new TransactionAbortedException(ex);
                    }
                }

                try
                {
                    await CommitAsync(batch, ct);
                }
                catch (KafkaTransactionAbortedException ex) when (++commitAborts <= MaxCommitAborts)
                {
                    // Nothing of the transaction is on the topic; all its pairs go again in a new one.
                    throw new TransactionAbortedException(ex);
                }
                catch (Exception ex) when (ex is not TopicDivergedException and not TransactionOutcomeUnknownException
                    && (ex is not OperationCanceledException || !ct.IsCancellationRequested))
                {
                    failed.AddRange(batch.Pairs.Select(p => (p, ex)));
                    return new RightsPublicationResult(published, failed);
                }
                published.AddRange(batch.Pairs);
                return new RightsPublicationResult(published, failed);
            }
            catch (TopicDivergedException ex)
            {
                // An abort that fails throws TransactionOutcomeUnknownException instead: the call fails.
                await batch.AbortAsync();
                reason = ex.Message;
                topic = null;
            }
            catch (TransactionAbortedException) when (batch.Transaction is null)
            {
                // Nothing reached the topic; the other pairs go on in a new batch.
                reason = null;
            }
            catch (TransactionAbortedException ex)
            {
                await batch.AbortAsync();
                _logger.LogWarning(ex.InnerException, "Aborted a transaction of {Topic} after {Count} events; its {Pairs} pairs sent go again in a new one.",
                    Topic, batch.Count, batch.Pairs.Count);
                // Not counted as a reconcile: the topic did not change under the publication.
                reconciles--;
                reason = "a transaction was aborted";
                topic = null;
            }
            finally
            {
                // Aborts a transaction that did not commit.
                await batch.DisposeAsync();
                _progress.EndBatch();
            }
        }
    }

    /// <summary>
    /// Reads the topic back, from the recorded end if it only grew since, otherwise from the start, and
    /// makes the publication state what its committed messages say, together with the topic's id and end.
    /// </summary>
    private async Task<TopicPosition> ReconcileAsync(TopicPosition? position, TopicState topic, string reason, CancellationToken ct)
    {
        var from = position is not null && position.GrewSince(topic.TopicId, topic.HighWatermark) ? position.NextOffset : 0;
        if (from == 0)
            _logger.LogWarning("Reading {Topic} back, as {Reason}.", Topic, reason);
        else
            _logger.LogInformation("Reading {Topic} from {From}, as {Reason}.", Topic, from, reason);

        var onTopic = new Dictionary<ClassificationRightsKey, string?>();
        await _reader.ReadAsync(Topic, from, topic.HighWatermark, message => Fold(onTopic, message), ct);

        position ??= new TopicPosition(Topic);
        position.ReadBack(topic.TopicId, topic.HighWatermark);
        await _publications.ReconcileAsync(onTopic, replace: from == 0, position, CancellationToken.None);

        _logger.LogInformation("Read {Count} keys of {Topic} up to offset {End}.", onTopic.Count, Topic, topic.HighWatermark);
        return position;
    }

    /// <summary>Folds one message read back into the state of the topic: the hash of an upsert, null for a tombstone.</summary>
    internal void Fold(Dictionary<ClassificationRightsKey, string?> state, TopicMessage message)
    {
        if (!AccessEventKeys.TryParseClassificationRights(message.Key, out var useCaseId, out var userGroupId, out var classification))
        {
            _logger.LogWarning("Skipping the message at offset {Offset} of {Topic}: its key {Key} is none of the contract.", message.Offset, Topic, message.Key);
            return;
        }
        var key = new ClassificationRightsKey(useCaseId, userGroupId, classification);
        if (message.Value is null)
        {
            state[key] = null;
            return;
        }
        message.Headers.TryGetValue(AccessEventHeaders.Type, out var eventType);
        if (eventType != AccessEventTypes.ClassificationRightsUpserted)
        {
            _logger.LogWarning("Skipping the message at offset {Offset} of {Topic}: no rights upsert ({EventType}).",
                message.Offset, Topic, eventType ?? "no event type");
            return;
        }
        state[key] = PublicationHash.Of(message.Value);
    }

    /// <summary>
    /// Expands the rules of a use case and user group into its rows and finds what differs of its
    /// rights from the topic: the classes whose rights changed and those without rights any more. The
    /// rights are read and compared <see cref="Chunk"/> classes at a time; only the identifiers of what
    /// differs are kept.
    /// </summary>
    private async Task<PairChanges> PrepareAsync(PendingRightsPublication pair, CancellationToken ct)
    {
        var (useCaseId, userGroupId) = (pair.UseCaseId, pair.UserGroupId);
        if (await _rules.ExpandAsync(useCaseId, userGroupId, ct) is { } expansion && expansion.Created + expansion.Updated + expansion.Deleted > 0)
        {
            _logger.LogInformation(
                "Expanded the rules of user group {UserGroupId} in use case {UseCaseId}: {Created} rights created, {Updated} updated, {Deleted} deleted.",
                userGroupId, useCaseId, expansion.Created, expansion.Updated, expansion.Deleted);
        }

        var published = await _publications.GetPublishedHashesAsync(useCaseId, userGroupId, ct);
        var classifications = (await _publications.GetRightClassificationsAsync(useCaseId, userGroupId, ct)).Order(StringComparer.Ordinal).ToList();
        var changed = new List<string>();
        var unchanged = 0;
        foreach (var chunk in classifications.Chunk(Chunk))
        {
            foreach (var rights in ClassificationRightsMapper.Map(useCaseId, userGroupId, await _publications.GetRightsAsync(useCaseId, userGroupId, chunk, ct)))
            {
                // What is left in published afterwards has no active rights any more.
                if (published.Remove(rights.ClassificationIdentifier, out var previous) && previous == rights.Hash)
                    unchanged++;
                else
                    changed.Add(rights.ClassificationIdentifier);
            }
        }
        var gone = published.Keys.Order(StringComparer.Ordinal).ToList();
        return new PairChanges(useCaseId, userGroupId, changed, gone, unchanged);
    }

    /// <summary>Sends what differs of the rights of a pair in the batch's transaction, one message per class.</summary>
    /// <exception cref="TopicDivergedException">An acknowledged offset was not one the record allows.</exception>
    private async Task SendAsync(Batch batch, PairChanges pair, CancellationToken ct)
    {
        var (useCaseId, userGroupId) = (pair.UseCaseId, pair.UserGroupId);
        var total = pair.Changed.Count + pair.Gone.Count;
        if (total == 0)
            return;
        _progress.Begin(useCaseId, userGroupId, total, batch.Count);
        batch.Transaction ??= await _transactions.BeginAsync(Topic, ct);

        // Sent, not yet acknowledged; kept in the batch in this order once acknowledged.
        var inFlight = new Queue<(Task<long> Delivery, ClassificationRightsKey Key, string? Hash)>();

        async Task AcknowledgeOldestAsync()
        {
            var (delivery, key, hash) = inFlight.Dequeue();
            var offset = await delivery;
            if (!batch.Position.TryAdvance(offset))
                throw new TopicDivergedException(Topic, offset, batch.Position.NextOffset);
            batch.Published.Add((key, hash));
            batch.Count++;
            _progress.Advance();
        }

        async Task EnqueueAsync(string classificationIdentifier, byte[]? body, string? hash)
        {
            while (inFlight.Count >= MaxInFlightMessages)
                await AcknowledgeOldestAsync();
            var key = AccessEventKeys.ClassificationRights(useCaseId, userGroupId, classificationIdentifier);
            var headers = AccessEventHeaders.Create(
                body is null ? AccessEventTypes.ClassificationRightsDeleted : AccessEventTypes.ClassificationRightsUpserted,
                _source, DateTimeOffset.UtcNow, tombstone: body is null);
            inFlight.Enqueue((batch.Transaction!.ProduceAsync(key, body, headers, ct), new ClassificationRightsKey(useCaseId, userGroupId, classificationIdentifier), hash));
        }

        try
        {
            // The rights are read again a few classes at a time, so a pair holds only those in memory.
            // A class whose rights are gone since PrepareAsync gets a tombstone: what is sent is what the
            // database holds now, and a save meanwhile has requested the pair again anyway.
            foreach (var chunk in pair.Changed.Chunk(Chunk))
            {
                var encoded = ClassificationRightsMapper.Map(useCaseId, userGroupId, await _publications.GetRightsAsync(useCaseId, userGroupId, chunk, ct))
                    .ToDictionary(r => r.ClassificationIdentifier, StringComparer.Ordinal);
                foreach (var classificationIdentifier in chunk)
                {
                    if (encoded.Remove(classificationIdentifier, out var rights))
                        await EnqueueAsync(classificationIdentifier, rights.Body, rights.Hash);
                    else
                        await EnqueueAsync(classificationIdentifier, null, null);
                }
            }

            foreach (var classificationIdentifier in pair.Gone)
                await EnqueueAsync(classificationIdentifier, null, null);

            while (inFlight.Count > 0)
                await AcknowledgeOldestAsync();
        }
        catch
        {
            // The transaction is aborted; what is still in flight does not count.
            await Task.WhenAll(inFlight.Select(f => (Task)f.Delivery)).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            throw;
        }
        finally
        {
            _progress.End();
        }

        _logger.LogInformation(
            "Sent the rights of user group {UserGroupId} in use case {UseCaseId}: {Upserted} classifications upserted, {Deleted} deleted, {Unchanged} unchanged.",
            userGroupId, useCaseId, pair.Changed.Count, pair.Gone.Count, pair.Unchanged);
    }

    /// <summary>
    /// Commits the batch's transaction, then records what it sent and closes the requests of its pairs.
    /// A batch without messages only closes the requests.
    /// </summary>
    private async Task CommitAsync(Batch batch, CancellationToken ct)
    {
        if (batch.Transaction is { } transaction)
        {
            await transaction.CommitAsync(ct);
            await batch.DisposeAsync();
            // The topic ends behind the commit marker now; no need to ask the broker.
            batch.Position.Committed();
            _logger.LogInformation("Committed {Count} events of {Pairs} use cases and user groups to {Topic}.", batch.Count, batch.Pairs.Count, Topic);
        }

        // Not cancelled with the call: the transaction is on the topic.
        await _publications.RecordPublishedAsync(batch.Published, CancellationToken.None);
        foreach (var pair in batch.Pairs)
        {
            // Requests written while publishing have a higher id and stay for the next call.
            await _publications.CompleteAsync(pair.UseCaseId, pair.UserGroupId, pair.LastRequestId, CancellationToken.None);
        }
    }

    /// <summary>What differs of the rights of a use case and user group from the topic.</summary>
    private sealed record PairChanges(
        Guid UseCaseId, Guid UserGroupId, IReadOnlyList<string> Changed, IReadOnlyList<string> Gone, int Unchanged);

    /// <summary>One transaction: the events the broker acknowledged and the pairs sent. Disposing it ends the transaction, aborting it unless committed.</summary>
    private sealed class Batch(TopicPosition position) : IAsyncDisposable
    {
        public TopicPosition Position { get; } = position;

        /// <summary>The open transaction, begun with the first message.</summary>
        public IKafkaTransaction? Transaction { get; set; }

        /// <summary>The events acknowledged so far.</summary>
        public long Count { get; set; }

        /// <summary>What was acknowledged, recorded once committed: the hash of an upsert, null for a tombstone.</summary>
        public List<(ClassificationRightsKey Key, string? Hash)> Published { get; } = [];

        /// <summary>The pairs whose changes are all in the batch, closed once it commits.</summary>
        public List<PendingRightsPublication> Pairs { get; } = [];

        /// <summary>Aborts the open transaction, if any.</summary>
        /// <exception cref="TransactionOutcomeUnknownException">The abort failed.</exception>
        public async Task AbortAsync()
        {
            if (Transaction is { } transaction)
                await transaction.AbortAsync(CancellationToken.None);
        }

        public async ValueTask DisposeAsync()
        {
            var transaction = Transaction;
            Transaction = null;
            if (transaction is not null)
                await transaction.DisposeAsync();
        }
    }
}
