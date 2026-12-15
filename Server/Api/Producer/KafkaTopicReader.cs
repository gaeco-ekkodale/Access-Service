// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Text;
using Gaeco.Access.Api.Options;
using Confluent.Kafka;
using Microsoft.Extensions.Options;

namespace Gaeco.Access.Api.Producer;

/// <summary>A committed message read back from a topic; <see cref="Value"/> null for a tombstone.</summary>
/// <param name="Offset">Its offset.</param>
/// <param name="Key">Its key.</param>
/// <param name="Headers">Its headers, the last value of each name.</param>
/// <param name="Value">Its body, or null for a tombstone.</param>
public sealed record TopicMessage(long Offset, string? Key, IReadOnlyDictionary<string, string> Headers, byte[]? Value);

/// <summary>Reads a topic of the service back.</summary>
public interface ITopicReader
{
    /// <summary>
    /// Passes the committed messages of the one partition of <paramref name="topic"/> from
    /// <paramref name="from"/> up to <paramref name="until"/> (exclusive) to <paramref name="onMessage"/>,
    /// in order. Aborted transactions and transaction markers are left out.
    /// </summary>
    /// <param name="topic">The topic.</param>
    /// <param name="from">The first offset to read.</param>
    /// <param name="until">The end to read to, as read before.</param>
    /// <param name="onMessage">Called for every message.</param>
    /// <param name="ct">A cancellation token.</param>
    Task ReadAsync(string topic, long from, long until, Action<TopicMessage> onMessage, CancellationToken ct = default);
}

/// <summary>Reads with a consumer of its own, <c>read_committed</c>, assigned without joining its group.</summary>
public sealed class KafkaTopicReader : ITopicReader
{
    /// <summary>The longest wait for the next message before the read fails.</summary>
    private static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(30);

    private readonly KafkaOptions _options;

    /// <summary>The connection state of the consumers of all reads.</summary>
    private readonly KafkaConnectionLog _connection;

    /// <summary>Initializes a new instance of the <see cref="KafkaTopicReader"/> class.</summary>
    /// <param name="options">The Kafka options.</param>
    /// <param name="logger">The logger.</param>
    public KafkaTopicReader(IOptions<KafkaOptions> options, ILogger<KafkaTopicReader> logger)
    {
        _options = options.Value;
        _connection = new KafkaConnectionLog(logger, $"{_options.AppId} topic reader");
    }

    /// <inheritdoc />
    public Task ReadAsync(string topic, long from, long until, Action<TopicMessage> onMessage, CancellationToken ct = default) => Task.Run(() =>
    {
        if (from >= until)
            return;
        var config = new ConsumerConfig
        {
            BootstrapServers = _options.Address,
            GroupId = _options.ConsumerGroup("topic-reader"),
            IsolationLevel = IsolationLevel.ReadCommitted,
            EnableAutoCommit = false,
            EnableAutoOffsetStore = false,
            EnablePartitionEof = true,
            // A topic that changes while it is read fails the read rather than skipping.
            AutoOffsetReset = AutoOffsetReset.Error,
            // Small buffers: a message is at most AccessEventJson.MaxMessageBytes, passed on one at a time.
            MessageMaxBytes = 2 * 1024 * 1024,
            MaxPartitionFetchBytes = 2 * 1024 * 1024,
            FetchMaxBytes = 4 * 1024 * 1024,
            QueuedMaxMessagesKbytes = 4096,
        };
        _options.ApplyLogin(config);
        using var consumer = new ConsumerBuilder<string?, byte[]?>(config)
            .SetLogHandler(_connection.OnLog)
            .SetErrorHandler(_connection.OnError)
            .Build();
        consumer.Assign(new TopicPartitionOffset(topic, 0, from == 0 ? Offset.Beginning : new Offset(from)));
        try
        {
            var lastProgress = DateTime.UtcNow;
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                var result = consumer.Consume(TimeSpan.FromSeconds(1));
                if (result is null)
                {
                    if (DateTime.UtcNow - lastProgress > StallTimeout)
                        throw new InvalidOperationException($"Reading {topic} stalled before {until}.");
                    continue;
                }
                lastProgress = DateTime.UtcNow;
                _connection.Reachable();
                // The end of the committed data; markers and aborted messages carry no message.
                if (result.IsPartitionEOF)
                {
                    if (result.Offset.Value >= until)
                        return;
                    continue;
                }
                if (result.Offset.Value >= until)
                    return;
                onMessage(new TopicMessage(
                    result.Offset.Value,
                    result.Message.Key,
                    (result.Message.Headers ?? []).GroupBy(h => h.Key).ToDictionary(g => g.Key, g => Encoding.UTF8.GetString(g.Last().GetValueBytes())),
                    result.Message.Value));
            }
        }
        finally
        {
            consumer.Close();
        }
    }, ct);
}
