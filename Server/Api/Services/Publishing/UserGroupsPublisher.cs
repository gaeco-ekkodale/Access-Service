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

/// <summary>
/// Brings the compacted Gaeco.Access.Contracts user group topic up to date with the stored user groups: a
/// <see cref="UserGroupUpserted"/> per new or changed group and a tombstone per group no longer stored,
/// all of one call in one Kafka transaction, recorded once it is committed.
/// </summary>
/// <remarks>
/// <para>One call, under the user group publishing lock:</para>
/// <list type="number">
/// <item>
/// Only the first call after the start, and the first after a failure (<c>checkTopic</c>), or without a
/// record: initialize the producer, create the topic if it is missing, set its settings back if they
/// drifted, and compare it (id, end) with the <see cref="TopicPosition"/>. The same topic grown since is
/// read from the recorded end; otherwise, or without a record, the whole topic is read. What the
/// committed messages say becomes the publication state.
/// </item>
/// <item>Send what differs from the publication state in one transaction and record it once committed.</item>
/// </list>
/// <para>
/// A call with nothing to send makes no broker call. A message the broker puts elsewhere than at the
/// recorded end (the topic was recreated, lost messages or got others) aborts the transaction and
/// reconciles at once. A failure aborts it and records nothing; the next call sends the differences
/// again.
/// </para>
/// <para>
/// A commit the broker reports as retriable is committed again (<see cref="IKafkaTransaction.CommitAsync"/>).
/// One the broker requires to be aborted is aborted and sent again in a new transaction, up to
/// <see cref="MaxCommitAborts"/> times. If the outcome of a transaction is unknown (the producer failed
/// fatally, or an abort failed), nothing is recorded and the call fails: the next call compares the
/// topic with the record first.
/// </para>
/// </remarks>
public class UserGroupsPublisher
{
    /// <summary>The reconciles one call does at most when the topic keeps changing under it.</summary>
    private const int MaxReconciles = 3;

    /// <summary>The transactions one call sends again after the broker required their commit to be aborted.</summary>
    internal const int MaxCommitAborts = 3;

    private const string Topic = AccessTopics.UserGroups;

    private readonly IUserGroupPublicationRepository _publications;
    private readonly IKafkaTransactions _transactions;
    private readonly ITopicAdmin _topics;
    private readonly ITopicReader _reader;
    private readonly string _source;
    private readonly ILogger<UserGroupsPublisher> _logger;

    /// <summary>Initializes a new instance of the <see cref="UserGroupsPublisher"/> class.</summary>
    /// <param name="publications">The repository for the publication state.</param>
    /// <param name="transactions">The transactional producers.</param>
    /// <param name="topics">Creates the topic and reads its id and end.</param>
    /// <param name="reader">Reads the topic back.</param>
    /// <param name="kafka">The Kafka options, for the service's id on the topic.</param>
    /// <param name="logger">The logger.</param>
    public UserGroupsPublisher(
        IUserGroupPublicationRepository publications,
        IKafkaTransactions transactions,
        ITopicAdmin topics,
        ITopicReader reader,
        IOptions<KafkaOptions> kafka,
        ILogger<UserGroupsPublisher> logger)
    {
        _publications = publications;
        _transactions = transactions;
        _topics = topics;
        _reader = reader;
        _source = kafka.Value.AppId;
        _logger = logger;
    }

    /// <summary>Publishes what changed of the user groups since they were last published.</summary>
    /// <param name="checkTopic">Whether to compare the topic with the record first, as at the start.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>False, with nothing done, if another publication of the user groups holds the lock.</returns>
    /// <exception cref="TransactionOutcomeUnknownException">Whether a transaction committed is unknown; nothing of it is recorded.</exception>
    public async Task<bool> PublishAsync(bool checkTopic, CancellationToken ct = default)
    {
        await using var publishingLock = await _publications.TryLockPublishingAsync(ct);
        if (publishingLock is null)
        {
            _logger.LogDebug("Another publication of the user groups is running; skipping this one.");
            return false;
        }

        var position = await _publications.GetPositionAsync(Topic, ct);
        var publications = await _publications.GetPublicationsAsync(ct);
        TopicState? topic = null;
        string? reason = null;
        if (checkTopic || position is null)
        {
            // Aborts a transaction a crashed instance left open, so the end is read behind its marker.
            await _transactions.InitializeAsync(Topic, ct);
            topic = await _topics.EnsureTopicAsync(Topic, ct);
            reason = position is null ? "nothing is recorded of it yet" : position.Disagreement(topic.TopicId, topic.HighWatermark);
        }

        for (int reconciles = 0, commitAborts = 0; ; )
        {
            if (reason is not null)
            {
                if (++reconciles > MaxReconciles)
                    throw new InvalidOperationException($"Topic {Topic} keeps changing while it is written: {reason}.");
                topic ??= await _topics.EnsureTopicAsync(Topic, ct);
                position = await ReconcileAsync(position, topic, publications, reason, ct);
            }

            try
            {
                await SendChangesAsync(position!, publications, ct);
                return true;
            }
            catch (TopicDivergedException ex)
            {
                reason = ex.Message;
                topic = null;
            }
            catch (KafkaTransactionAbortedException ex) when (++commitAborts <= MaxCommitAborts)
            {
                _logger.LogWarning(ex, "Aborted a transaction of {Topic}; its user groups go again in a new one.", Topic);
                // Not counted as a reconcile: the topic did not change under the publication.
                reconciles--;
                reason = "a transaction was aborted";
                topic = null;
            }
        }
    }

    /// <summary>
    /// Reads the topic back, from the recorded end if it only grew since, otherwise from the start, and
    /// makes the publication state what its committed messages say, together with the topic's id and
    /// end, in one transaction.
    /// </summary>
    private async Task<TopicPosition> ReconcileAsync(
        TopicPosition? position, TopicState topic, Dictionary<Guid, UserGroupPublication> publications, string reason, CancellationToken ct)
    {
        var from = position is not null && position.GrewSince(topic.TopicId, topic.HighWatermark) ? position.NextOffset : 0;
        if (from == 0)
            _logger.LogWarning("Reading {Topic} back, as {Reason}.", Topic, reason);
        else
            _logger.LogInformation("Reading {Topic} from {From}, as {Reason}.", Topic, from, reason);

        var onTopic = new Dictionary<Guid, string?>();
        await _reader.ReadAsync(Topic, from, topic.HighWatermark, message => Fold(onTopic, message), ct);

        if (from == 0)
        {
            foreach (var groupId in publications.Keys.Where(id => !onTopic.ContainsKey(id)).ToList())
                onTopic[groupId] = null;
        }
        foreach (var (groupId, hash) in onTopic)
        {
            publications.TryGetValue(groupId, out var publication);
            if (hash is null)
            {
                if (publication is not null)
                {
                    publications.Remove(groupId);
                    _publications.Remove(publication);
                }
                continue;
            }
            if (publication is null)
            {
                publication = new UserGroupPublication(groupId);
                publications.Add(groupId, publication);
                _publications.Add(publication);
            }
            publication.Published(hash);
        }
        if (position is null)
        {
            position = new TopicPosition(Topic);
            _publications.Add(position);
        }
        position.ReadBack(topic.TopicId, topic.HighWatermark);
        await _publications.SaveChangesAsync(CancellationToken.None);

        _logger.LogInformation("Read {Count} user groups of {Topic} up to offset {End}.", onTopic.Count, Topic, topic.HighWatermark);
        return position;
    }

    /// <summary>Folds one message read back into the state of the topic: the hash of an upsert, null for a tombstone.</summary>
    internal void Fold(Dictionary<Guid, string?> state, TopicMessage message)
    {
        if (!AccessEventKeys.TryParseUserGroup(message.Key, out var groupId))
        {
            _logger.LogWarning("Skipping the message at offset {Offset} of {Topic}: its key {Key} is none of the contract.", message.Offset, Topic, message.Key);
            return;
        }
        if (message.Value is null)
        {
            state[groupId] = null;
            return;
        }
        message.Headers.TryGetValue(AccessEventHeaders.Type, out var eventType);
        if (eventType != AccessEventTypes.UserGroupUpserted)
        {
            _logger.LogWarning("Skipping the message at offset {Offset} of {Topic}: no user group upsert ({EventType}).",
                message.Offset, Topic, eventType ?? "no event type");
            return;
        }
        state[groupId] = PublicationHash.Of(message.Value);
    }

    /// <summary>Sends what differs from <paramref name="publications"/> in one transaction and records it once committed.</summary>
    /// <exception cref="TopicDivergedException">An acknowledged offset was not one the record allows.</exception>
    private async Task SendChangesAsync(TopicPosition position, Dictionary<Guid, UserGroupPublication> publications, CancellationToken ct)
    {
        var groups = await _publications.GetUserGroupsAsync(ct);

        var changes = new List<(Guid UserGroupId, byte[]? Body, string? Hash)>();
        foreach (var group in groups.OrderBy(g => g.Id))
        {
            var body = AccessEventJson.SerializeToUtf8Bytes(new UserGroupUpserted
            {
                UserGroupId = group.Id,
                Name = group.Name,
                Path = string.IsNullOrEmpty(group.Path) ? "/" + group.Name : group.Path,
            });
            var hash = PublicationHash.Of(body);
            if (publications.GetValueOrDefault(group.Id)?.Hash != hash)
                changes.Add((group.Id, body, hash));
        }
        var stored = groups.Select(g => g.Id).ToHashSet();
        foreach (var groupId in publications.Keys.Where(id => !stored.Contains(id)).Order())
            changes.Add((groupId, null, null));
        if (changes.Count == 0)
            return;

        await using (var transaction = await _transactions.BeginAsync(Topic, ct))
        {
            try
            {
                foreach (var (groupId, body, _) in changes)
                {
                    var headers = AccessEventHeaders.Create(
                        body is null ? AccessEventTypes.UserGroupDeleted : AccessEventTypes.UserGroupUpserted, _source, DateTimeOffset.UtcNow, tombstone: body is null);
                    var offset = await transaction.ProduceAsync(AccessEventKeys.UserGroup(groupId), body, headers, ct);
                    if (!position.TryAdvance(offset))
                        throw new TopicDivergedException(Topic, offset, position.NextOffset);
                }
            }
            catch (TopicDivergedException)
            {
                // An abort that fails throws TransactionOutcomeUnknownException instead: the call fails.
                await transaction.AbortAsync(CancellationToken.None);
                throw;
            }
            await transaction.CommitAsync(ct);
        }
        // The topic ends behind the commit marker now; no need to ask the broker.
        position.Committed();

        foreach (var (groupId, _, hash) in changes)
        {
            publications.TryGetValue(groupId, out var publication);
            if (hash is null)
            {
                publications.Remove(groupId);
                _publications.Remove(publication!);
                continue;
            }
            if (publication is null)
            {
                publication = new UserGroupPublication(groupId);
                publications.Add(groupId, publication);
                _publications.Add(publication);
            }
            publication.Published(hash);
        }
        await _publications.SaveChangesAsync(CancellationToken.None);
        _logger.LogInformation("Published {Count} user group events in one transaction.", changes.Count);
    }
}
