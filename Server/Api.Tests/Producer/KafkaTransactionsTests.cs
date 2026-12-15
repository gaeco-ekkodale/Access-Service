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
using Confluent.Kafka;
using Gaeco.Access.Contracts;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace Gaeco.Access.Api.Tests.Producer;

/// <summary>How <see cref="KafkaTransactions"/> handles the errors of a transactional producer.</summary>
public sealed class KafkaTransactionsTests
{
    private const string Topic = AccessTopics.ClassificationRights;

    private readonly List<IProducer<string, byte[]?>> _producers = [];
    private readonly Queue<Exception> _commitErrors = new();
    private Exception? _abortError;
    private Exception? _produceError;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Commit_RetriableError_IsCommittedAgainWithoutAborting()
    {
        _commitErrors.Enqueue(Retriable());
        _commitErrors.Enqueue(Retriable());
        using var transactions = Create();

        await using (var transaction = await transactions.BeginAsync(Topic, Ct))
        {
            await transaction.ProduceAsync("key", [1], [], Ct);
            await transaction.CommitAsync(Ct);
        }

        var producer = _producers.ShouldHaveSingleItem();
        producer.Received(3).CommitTransaction(Arg.Any<TimeSpan>());
        producer.DidNotReceive().AbortTransaction(Arg.Any<TimeSpan>());
        await AssertKeptAsync(transactions);
    }

    [Fact]
    public async Task Commit_RetriableErrorEveryTime_OutcomeUnknown_TheProducerIsCreatedAnewWithoutAborting()
    {
        for (var i = 0; i < KafkaTransactions.MaxCommitAttempts; i++)
            _commitErrors.Enqueue(Retriable());
        using var transactions = Create();

        await using (var transaction = await transactions.BeginAsync(Topic, Ct))
            await Should.ThrowAsync<TransactionOutcomeUnknownException>(() => transaction.CommitAsync(Ct));

        _producers[0].Received(KafkaTransactions.MaxCommitAttempts).CommitTransaction(Arg.Any<TimeSpan>());
        _producers[0].DidNotReceive().AbortTransaction(Arg.Any<TimeSpan>());
        await AssertCreatedAnewAsync(transactions);
    }

    [Fact]
    public async Task Commit_RequiresAbort_IsAborted_AndTheProducerKept()
    {
        _commitErrors.Enqueue(new KafkaTxnRequiresAbortException(new Error(ErrorCode.InvalidTxnState, "abortable")));
        using var transactions = Create();

        await using (var transaction = await transactions.BeginAsync(Topic, Ct))
            await Should.ThrowAsync<KafkaTransactionAbortedException>(() => transaction.CommitAsync(Ct));

        _producers[0].Received(1).AbortTransaction(Arg.Any<TimeSpan>());
        await AssertKeptAsync(transactions);
    }

    [Fact]
    public async Task Commit_RequiresAbort_AndTheAbortFails_OutcomeUnknown_TheProducerIsCreatedAnew()
    {
        _commitErrors.Enqueue(new KafkaTxnRequiresAbortException(new Error(ErrorCode.InvalidTxnState, "abortable")));
        _abortError = new KafkaException(new Error(ErrorCode.Local_TimedOut, "timed out"));
        using var transactions = Create();

        await using (var transaction = await transactions.BeginAsync(Topic, Ct))
            await Should.ThrowAsync<TransactionOutcomeUnknownException>(() => transaction.CommitAsync(Ct));

        _producers[0].Received(1).AbortTransaction(Arg.Any<TimeSpan>());
        await AssertCreatedAnewAsync(transactions);
    }

    [Fact]
    public async Task Commit_FatalError_OutcomeUnknown_TheProducerIsCreatedAnewWithoutAborting()
    {
        _commitErrors.Enqueue(Fenced());
        using var transactions = Create();

        await using (var transaction = await transactions.BeginAsync(Topic, Ct))
            await Should.ThrowAsync<TransactionOutcomeUnknownException>(() => transaction.CommitAsync(Ct));

        _producers[0].Received(1).CommitTransaction(Arg.Any<TimeSpan>());
        _producers[0].DidNotReceive().AbortTransaction(Arg.Any<TimeSpan>());
        await AssertCreatedAnewAsync(transactions);
    }

    [Fact]
    public async Task Produce_FatalError_OutcomeUnknown_TheProducerIsCreatedAnewWithoutAborting()
    {
        _produceError = new ProduceException<string, byte[]?>(new Error(ErrorCode.Local_Fenced, "fenced"), new DeliveryResult<string, byte[]?>());
        using var transactions = Create();

        await using (var transaction = await transactions.BeginAsync(Topic, Ct))
        {
            await Should.ThrowAsync<TransactionOutcomeUnknownException>(() => transaction.ProduceAsync("key", [1], [], Ct));
            await Should.ThrowAsync<TransactionOutcomeUnknownException>(() => transaction.AbortAsync(Ct));
        }

        _producers[0].DidNotReceive().AbortTransaction(Arg.Any<TimeSpan>());
        await AssertCreatedAnewAsync(transactions);
    }

    [Fact]
    public async Task Produce_Error_IsThrown_AndDisposingAborts()
    {
        _produceError = new ProduceException<string, byte[]?>(new Error(ErrorCode.MsgSizeTooLarge, "too large"), new DeliveryResult<string, byte[]?>());
        using var transactions = Create();

        await using (var transaction = await transactions.BeginAsync(Topic, Ct))
            await Should.ThrowAsync<ProduceException<string, byte[]?>>(() => transaction.ProduceAsync("key", [1], [], Ct));

        _producers[0].Received(1).AbortTransaction(Arg.Any<TimeSpan>());
        await AssertKeptAsync(transactions);
    }

    [Fact]
    public async Task Abort_Fails_OutcomeUnknown_TheProducerIsCreatedAnew()
    {
        _abortError = new KafkaException(new Error(ErrorCode.Local_TimedOut, "timed out"));
        using var transactions = Create();

        await using (var transaction = await transactions.BeginAsync(Topic, Ct))
            await Should.ThrowAsync<TransactionOutcomeUnknownException>(() => transaction.AbortAsync(Ct));

        await AssertCreatedAnewAsync(transactions);
    }

    [Fact]
    public async Task Dispose_AbortFails_TheProducerIsCreatedAnew()
    {
        _abortError = new KafkaException(new Error(ErrorCode.Local_TimedOut, "timed out"));
        using var transactions = Create();

        await using (await transactions.BeginAsync(Topic, Ct))
        {
        }

        _producers[0].Received(1).AbortTransaction(Arg.Any<TimeSpan>());
        await AssertCreatedAnewAsync(transactions);
    }

    /// <summary>The next transaction runs on the same producer.</summary>
    private async Task AssertKeptAsync(KafkaTransactions transactions)
    {
        _abortError = null;
        await using (await transactions.BeginAsync(Topic, Ct))
        {
        }
        var producer = _producers.ShouldHaveSingleItem();
        producer.DidNotReceive().Dispose();
        producer.Received(2).BeginTransaction();
    }

    /// <summary>The producer is disposed and the next transaction initializes a new one.</summary>
    private async Task AssertCreatedAnewAsync(KafkaTransactions transactions)
    {
        _producers[0].Received(1).Dispose();
        _abortError = null;
        await using (await transactions.BeginAsync(Topic, Ct))
        {
        }
        _producers.Count.ShouldBe(2);
        _producers[1].Received(1).InitTransactions(Arg.Any<TimeSpan>());
        _producers[1].Received(1).BeginTransaction();
    }

    private KafkaTransactions Create() => new(
        Microsoft.Extensions.Options.Options.Create(new KafkaOptions { Address = "unused:9092" }),
        NullLogger<KafkaTransactions>.Instance,
        CreateProducer,
        TimeSpan.Zero);

    private IProducer<string, byte[]?> CreateProducer(ProducerConfig config)
    {
        config.TransactionalId.ShouldBe("core-access.rights");
        var producer = Substitute.For<IProducer<string, byte[]?>>();
        producer.When(p => p.CommitTransaction(Arg.Any<TimeSpan>())).Do(_ =>
        {
            if (_commitErrors.TryDequeue(out var error))
                throw error;
        });
        producer.When(p => p.AbortTransaction(Arg.Any<TimeSpan>())).Do(_ =>
        {
            if (_abortError is { } error)
                throw error;
        });
        producer.ProduceAsync(Arg.Any<string>(), Arg.Any<Message<string, byte[]?>>(), Arg.Any<CancellationToken>()).Returns(_ =>
            _produceError is { } error
                ? Task.FromException<DeliveryResult<string, byte[]?>>(error)
                : Task.FromResult(new DeliveryResult<string, byte[]?> { Offset = 7 }));
        _producers.Add(producer);
        return producer;
    }

    private static KafkaRetriableException Retriable() => new(new Error(ErrorCode.RequestTimedOut, "timed out"));

    private static KafkaException Fenced() => new(new Error(ErrorCode.Local_Fenced, "fenced", true));
}
