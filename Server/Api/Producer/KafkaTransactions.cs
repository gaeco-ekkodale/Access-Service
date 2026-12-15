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
using Gaeco.Access.Contracts;
using Microsoft.Extensions.Options;

namespace Gaeco.Access.Api.Producer;

/// <summary>
/// An open Kafka transaction on one topic. Disposing it without <see cref="CommitAsync"/> or
/// <see cref="AbortAsync"/> aborts it; if that abort fails, the producer is created anew.
/// </summary>
public interface IKafkaTransaction : IAsyncDisposable
{
    /// <summary>Sends a message in the transaction.</summary>
    /// <param name="key">The message key.</param>
    /// <param name="value">The UTF-8 JSON body, or null for a tombstone.</param>
    /// <param name="headers">The headers, as UTF-8 strings.</param>
    /// <param name="ct">A token to stop waiting for the acknowledgement.</param>
    /// <returns>The offset of the message, once acknowledged.</returns>
    /// <exception cref="TransactionOutcomeUnknownException">The producer failed fatally.</exception>
    Task<long> ProduceAsync(string key, byte[]? value, IReadOnlyList<KeyValuePair<string, string>> headers, CancellationToken ct = default);

    /// <summary>
    /// Commits the transaction. An error the broker reports as retriable commits again, without
    /// aborting, as the commit may already be under way.
    /// </summary>
    /// <param name="ct">A token to stop before the commit starts.</param>
    /// <exception cref="KafkaTransactionAbortedException">The broker required an abort, and the transaction is aborted.</exception>
    /// <exception cref="TransactionOutcomeUnknownException">Whether the transaction committed is unknown.</exception>
    Task CommitAsync(CancellationToken ct = default);

    /// <summary>Aborts the transaction: none of its messages becomes visible.</summary>
    /// <param name="ct">A cancellation token.</param>
    /// <exception cref="TransactionOutcomeUnknownException">The producer failed fatally or the abort failed.</exception>
    Task AbortAsync(CancellationToken ct = default);
}

/// <summary>The transactional producers of the service, one per topic.</summary>
public interface IKafkaTransactions
{
    /// <summary>
    /// Initializes the producer of <paramref name="topic"/> unless it is already, which aborts a
    /// transaction an earlier producer with the same <c>transactional.id</c> left open and fences it.
    /// Waits while a transaction of the topic is open.
    /// </summary>
    /// <param name="topic">One of <see cref="AccessTopics"/>.</param>
    /// <param name="ct">A cancellation token.</param>
    Task InitializeAsync(string topic, CancellationToken ct = default);

    /// <summary>
    /// Begins a transaction on <paramref name="topic"/>, initializing its producer first if it is not
    /// (<see cref="InitializeAsync"/>), e.g. after a failure. Only one transaction per topic is open at a
    /// time; the call waits for the open one to end.
    /// </summary>
    /// <param name="topic">One of <see cref="AccessTopics"/>.</param>
    /// <param name="ct">A cancellation token.</param>
    Task<IKafkaTransaction> BeginAsync(string topic, CancellationToken ct = default);
}

/// <summary>The broker required the transaction to be aborted, and it is: none of its messages is on the topic.</summary>
/// <param name="transactionalId">The <c>transactional.id</c> of the producer.</param>
/// <param name="cause">The error of the commit.</param>
public sealed class KafkaTransactionAbortedException(string transactionalId, Exception cause)
    : Exception($"the broker required the transaction of {transactionalId} to be aborted: {cause.Message}", cause);

/// <summary>
/// Whether the transaction committed is unknown: the producer failed fatally (e.g. fenced), an abort
/// failed or the commit kept failing. The producer is created anew for the next transaction; nothing of
/// this one may be recorded as published, and the topic is compared with the record before the next send.
/// </summary>
/// <param name="transactionalId">The <c>transactional.id</c> of the producer.</param>
/// <param name="cause">The error.</param>
public sealed class TransactionOutcomeUnknownException(string transactionalId, Exception cause)
    : Exception($"the producer of {transactionalId} failed, whether its transaction committed is unknown: {cause.Message}", cause);

/// <summary>
/// One transactional producer per topic with a fixed <c>transactional.id</c>,
/// <c>{client id}.{purpose}</c> (<see cref="TransactionalId"/>): Kafka fences an older producer with the
/// same id, so only one instance of the service writes a topic, and a restart aborts the transaction a
/// crashed instance left open.
/// </summary>
/// <remarks>
/// A fatal error, an abort that fails and a commit that keeps failing dispose the producer without
/// aborting; the next transaction creates a new one, whose initialization completes or aborts what the
/// old one left.
/// </remarks>
public sealed class KafkaTransactions : IKafkaTransactions, IDisposable
{
    /// <summary>The longest a transaction may stay open before the broker aborts it (Kafka's default maximum).</summary>
    internal const int TransactionTimeoutMs = 15 * 60 * 1000;

    /// <summary>The commit attempts of one transaction while the broker reports retriable errors.</summary>
    internal const int MaxCommitAttempts = 5;

    private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(30);

    private readonly KafkaOptions _options;
    private readonly ILogger<KafkaTransactions> _logger;
    private readonly Func<ProducerConfig, IProducer<string, byte[]?>>? _createProducer;
    private readonly TimeSpan _commitRetryDelay;
    private readonly Dictionary<string, Slot> _slots;

    /// <summary>Initializes a new instance of the <see cref="KafkaTransactions"/> class.</summary>
    /// <param name="options">The Kafka options.</param>
    /// <param name="logger">The logger.</param>
    public KafkaTransactions(IOptions<KafkaOptions> options, ILogger<KafkaTransactions> logger)
        : this(options, logger, null, TimeSpan.FromSeconds(1))
    {
    }

    /// <summary>Initializes a new instance of the <see cref="KafkaTransactions"/> class with its own producers.</summary>
    /// <param name="options">The Kafka options.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="createProducer">Creates a producer from its configuration; null for a Kafka producer.</param>
    /// <param name="commitRetryDelay">The wait before committing again after a retriable error.</param>
    internal KafkaTransactions(
        IOptions<KafkaOptions> options,
        ILogger<KafkaTransactions> logger,
        Func<ProducerConfig, IProducer<string, byte[]?>>? createProducer,
        TimeSpan commitRetryDelay)
    {
        _options = options.Value;
        _logger = logger;
        _createProducer = createProducer;
        _commitRetryDelay = commitRetryDelay;
        _slots = new Dictionary<string, Slot>
        {
            [AccessTopics.ClassificationRights] = new(TransactionalId(_options, AccessTopics.ClassificationRights), logger),
            [AccessTopics.UserGroups] = new(TransactionalId(_options, AccessTopics.UserGroups), logger),
        };
    }

    /// <summary>The <c>transactional.id</c> of the producer of a topic: <c>core-access.rights</c> or <c>core-access.usergroups</c>.</summary>
    /// <param name="options">The Kafka options.</param>
    /// <param name="topic">One of <see cref="AccessTopics"/>.</param>
    public static string TransactionalId(KafkaOptions options, string topic) => topic switch
    {
        AccessTopics.ClassificationRights => $"{options.AppId}.rights",
        AccessTopics.UserGroups => $"{options.AppId}.usergroups",
        _ => throw new ArgumentOutOfRangeException(nameof(topic), topic, "Not a topic of the AccessService."),
    };

    /// <inheritdoc />
    public async Task InitializeAsync(string topic, CancellationToken ct = default)
    {
        var slot = _slots[topic];
        await slot.Gate.WaitAsync(ct);
        try
        {
            await InitializeAsync(slot, ct);
        }
        finally
        {
            slot.Gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<IKafkaTransaction> BeginAsync(string topic, CancellationToken ct = default)
    {
        var slot = _slots[topic];
        await slot.Gate.WaitAsync(ct);
        try
        {
            await InitializeAsync(slot, ct);
            var producer = slot.Producer!;
            producer.BeginTransaction();
            return new Transaction(this, slot, producer, topic);
        }
        catch
        {
            Drop(slot);
            slot.Gate.Release();
            throw;
        }
    }

    /// <summary>Creates and initializes the producer of a slot unless it has one; the caller holds its gate.</summary>
    private async Task InitializeAsync(Slot slot, CancellationToken ct)
    {
        if (slot.Producer is not null)
            return;
        var config = CreateConfig(slot.TransactionalId);
        var producer = _createProducer?.Invoke(config) ?? new ProducerBuilder<string, byte[]?>(config)
            .SetLogHandler(slot.Connection.OnLog)
            .SetErrorHandler(slot.Connection.OnError)
            .Build();
        try
        {
            await Task.Run(() => producer.InitTransactions(CallTimeout), ct);
            slot.Connection.Reachable();
        }
        catch
        {
            producer.Dispose();
            throw;
        }
        slot.Producer = producer;
    }

    private ProducerConfig CreateConfig(string transactionalId)
    {
        var config = new ProducerConfig
        {
            BootstrapServers = _options.Address,
            TransactionalId = transactionalId,
            TransactionTimeoutMs = TransactionTimeoutMs,
            EnableIdempotence = true,
            Acks = Acks.All,
            CompressionType = CompressionType.Zstd,
            // Aligned with the broker's message.max.bytes.
            MessageMaxBytes = 10 * 1024 * 1024,
            // Only KafkaTopicAdmin creates the topics, with the settings of the contract.
            AllowAutoCreateTopics = false,
        };
        _options.ApplyLogin(config);
        return config;
    }

    /// <summary>Disposes the producer of a slot, so the next transaction starts with a new one.</summary>
    private static void Drop(Slot slot)
    {
        slot.Producer?.Dispose();
        slot.Producer = null;
    }

    /// <summary>
    /// Whether an error leaves the producer unusable. A delivery error does not always carry the flag,
    /// so the codes of a fenced or failed producer count as well.
    /// </summary>
    private static bool IsFatal(Error error) =>
        error.IsFatal || error.Code is ErrorCode.Local_Fatal or ErrorCode.Local_Fenced or ErrorCode.ProducerFenced;

    /// <summary>Disposes the producers.</summary>
    public void Dispose()
    {
        foreach (var slot in _slots.Values)
            Drop(slot);
    }

    private sealed class Slot(string transactionalId, ILogger logger)
    {
        public string TransactionalId { get; } = transactionalId;

        /// <summary>The connection state of the slot's producers, kept while they are created anew.</summary>
        public KafkaConnectionLog Connection { get; } = new(logger, transactionalId);

        public SemaphoreSlim Gate { get; } = new(1, 1);

        public IProducer<string, byte[]?>? Producer { get; set; }
    }

    private sealed class Transaction(KafkaTransactions owner, Slot slot, IProducer<string, byte[]?> producer, string topic) : IKafkaTransaction
    {
        private bool _ended;

        // Set by a send that failed fatally; sends complete on other threads.
        private volatile Exception? _fatal;

        public async Task<long> ProduceAsync(string key, byte[]? value, IReadOnlyList<KeyValuePair<string, string>> headers, CancellationToken ct = default)
        {
            var message = new Message<string, byte[]?> { Key = key, Value = value, Headers = [] };
            foreach (var (name, headerValue) in headers)
                message.Headers.Add(name, Encoding.UTF8.GetBytes(headerValue));
            try
            {
                var delivered = await producer.ProduceAsync(topic, message, ct);
                slot.Connection.Reachable();
                return delivered.Offset.Value;
            }
            catch (KafkaException ex) when (IsFatal(ex.Error))
            {
                // The producer is disposed when the transaction ends, after the other sends.
                _fatal = ex;
                throw new TransactionOutcomeUnknownException(slot.TransactionalId, ex);
            }
        }

        public async Task CommitAsync(CancellationToken ct = default)
        {
            ThrowIfFatal();
            ct.ThrowIfCancellationRequested();
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    await Task.Run(() => producer.CommitTransaction(CallTimeout), CancellationToken.None);
                    _ended = true;
                    slot.Connection.Reachable();
                    return;
                }
                catch (KafkaRetriableException ex) when (attempt < MaxCommitAttempts && !IsFatal(ex.Error))
                {
                    owner._logger.LogWarning(ex, "Committing the transaction of {TransactionalId} failed (attempt {Attempt}); committing again.",
                        slot.TransactionalId, attempt);
                    await Task.Delay(owner._commitRetryDelay, CancellationToken.None);
                }
                catch (KafkaTxnRequiresAbortException ex) when (!IsFatal(ex.Error))
                {
                    await AbortAsync(CancellationToken.None);
                    throw new KafkaTransactionAbortedException(slot.TransactionalId, ex);
                }
                catch (Exception ex)
                {
                    // Fatal, or still failing: the commit may have gone through, so no abort.
                    Lose();
                    throw new TransactionOutcomeUnknownException(slot.TransactionalId, ex);
                }
            }
        }

        public async Task AbortAsync(CancellationToken ct = default)
        {
            if (_ended)
                return;
            ThrowIfFatal();
            _ended = true;
            try
            {
                await Task.Run(() => producer.AbortTransaction(CallTimeout), CancellationToken.None);
            }
            catch (Exception ex)
            {
                Lose();
                throw new TransactionOutcomeUnknownException(slot.TransactionalId, ex);
            }
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                await AbortAsync();
            }
            catch (TransactionOutcomeUnknownException ex)
            {
                owner._logger.LogWarning(ex, "Ending the transaction of {TransactionalId} failed; the producer is created anew.", slot.TransactionalId);
            }
            finally
            {
                slot.Gate.Release();
            }
        }

        /// <summary>Ends the transaction and throws if a send failed fatally.</summary>
        private void ThrowIfFatal()
        {
            if (_fatal is { } fatal)
            {
                Lose();
                throw new TransactionOutcomeUnknownException(slot.TransactionalId, fatal);
            }
        }

        /// <summary>Ends the transaction without a word to the broker and disposes the producer; the caller holds the gate.</summary>
        private void Lose()
        {
            _ended = true;
            if (slot.Producer == producer)
                Drop(slot);
        }
    }
}
