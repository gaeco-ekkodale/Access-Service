// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Api.Producer;
using Gaeco.Access.Api.Services.Publishing;
using Gaeco.Access.Domain.Models.Enums;
using Confluent.Kafka;
using Gaeco.Access.Contracts;
using Shouldly;

namespace Gaeco.Access.Infrastructure.Tests.EndToEnd;

/// <summary>
/// The AccessService's publication and consuming services with <c>Gaeco.Access.Projection</c>
/// together, against a real broker and PostgreSQL, through the restores the platform has to survive.
/// Skipped when Docker is not available.
/// </summary>
public sealed class AccessTopicEndToEndTests : IClassFixture<KafkaPostgresFixture>
{
    private static readonly Guid UseCase1 = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid UseCase2 = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid Planners = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid Facility = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly Guid Lighting = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");

    private const string Wall = "IfcWall";
    private const string Door = "IfcDoor";
    private const string Slab = "IfcSlab";

    private static readonly string[] CloudEventsHeaders =
        [AccessEventHeaders.SpecVersion, AccessEventHeaders.Type, AccessEventHeaders.Id, AccessEventHeaders.Source, AccessEventHeaders.Time, AccessEventHeaders.ContentType];

    private readonly KafkaPostgresFixture _fixture;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public AccessTopicEndToEndTests(KafkaPostgresFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task FirstPublish_CreatesCompactedTopicsAndTheConsumerGetsEveryRightAndGroup()
    {
        await using var world = await CreateWorldAsync();
        await world.AddGroupAsync(Planners, "/Planners");
        await world.CommitAsync(UseCase1, Planners, (Wall, "FireRating", PropertyRight.Write), (Door, "Width", PropertyRight.Read));
        await world.CommitAsync(UseCase2, Planners, (Wall, "FireRating", PropertyRight.Read));

        (await world.PublishAsync()).ShouldBeTrue();
        var consumer = await world.StartConsumerAsync("a");
        await world.WaitUntilConvergedAsync(consumer);

        foreach (var topic in new[] { AccessTopics.ClassificationRights, AccessTopics.UserGroups })
        {
            var (partitions, configs) = await world.DescribeTopicAsync(topic);
            partitions.ShouldBe(1);
            foreach (var (name, value) in AccessTopics.Configs)
                configs[name].ShouldBe(value);
        }
        var rights = world.ReadTopic(AccessTopics.ClassificationRights);
        // One transaction of three upserts; the commit marker carries no message.
        rights.Select(r => r.EventType).ShouldBe(Enumerable.Repeat(AccessEventTypes.ClassificationRightsUpserted, 3));
        rights.ShouldAllBe(r => r.Headers.Order().SequenceEqual(CloudEventsHeaders.Order()));
        (await world.PositionAsync(AccessTopics.ClassificationRights)).NextOffset.ShouldBe(4);
        world.ReadTopic(AccessTopics.UserGroups).Select(r => r.Key).ShouldBe([AccessEventKeys.UserGroup(Planners)]);
        consumer.Progress.CaughtUp.ShouldBeTrue();
    }

    /// <summary>
    /// A transaction a crashed instance left open keeps <c>read_committed</c> readers from reading past
    /// it. The publication initializes the producers at start, before and without the publishing locks,
    /// which aborts it at once.
    /// </summary>
    [Fact]
    public async Task Start_InitializesTheProducers_AbortingATransactionACrashedInstanceLeftOpen()
    {
        await using var world = await CreateWorldAsync();
        using var crashed = await world.LeaveTransactionOpenAsync();
        (await world.CommittedEndAsync(AccessTopics.ClassificationRights)).ShouldBe(0);
        // Another instance holds the publishing locks, so no cycle runs.
        await using var publishingLock = await world.LockPublishingAsync();

        using var publication = world.PublicationService();
        await publication.StartAsync(Ct);
        try
        {
            // The open message at 0, the abort marker at 1. The broker itself would abort only after the
            // transaction timeout.
            var deadline = DateTime.UtcNow.AddSeconds(20);
            while (await world.CommittedEndAsync(AccessTopics.ClassificationRights) != 2)
            {
                (DateTime.UtcNow < deadline).ShouldBeTrue("The open transaction was not aborted.");
                await Task.Delay(200, Ct);
            }
        }
        finally
        {
            await publication.StopAsync(CancellationToken.None);
        }
        world.ReadTopic(AccessTopics.ClassificationRights).ShouldBeEmpty();
    }

    /// <summary>
    /// The hosted publication runs at the start and on the signal, and in between does not touch the
    /// database: an idle service polls nothing.
    /// </summary>
    [Fact]
    public async Task HostedPublication_PublishesAtTheStartAndOnTheSignal_AndSendsNothingWhileIdle()
    {
        await using var world = await CreateWorldAsync();
        await world.CommitAsync(UseCase1, Planners, (Wall, "FireRating", PropertyRight.Read));

        using var publication = world.PublicationService();
        await publication.StartAsync(Ct);
        try
        {
            await EventuallyAsync(() => RightsPublished(world) == 1);
            await world.Commands.WaitUntilQuietAsync(Ct);
            var idle = world.Commands.Count;
            await Task.Delay(TimeSpan.FromSeconds(3), Ct);
            world.Commands.Count.ShouldBe(idle);

            await world.CommitAsync(UseCase2, Planners, (Door, "Width", PropertyRight.Read));
            world.PublicationSignal.Notify();

            await EventuallyAsync(() => RightsPublished(world) == 2);
        }
        finally
        {
            await publication.StopAsync(CancellationToken.None);
        }
        world.ReadTopic(AccessTopics.ClassificationRights).Select(r => r.Key).ShouldBe([
            AccessEventKeys.ClassificationRights(UseCase1, Planners, Wall),
            AccessEventKeys.ClassificationRights(UseCase2, Planners, Door)]);
    }

    /// <summary>
    /// A projection's handlers request publications in its transaction, without the signal; the
    /// projection reporting that it has caught up, after the commit, starts the publication.
    /// </summary>
    [Fact]
    public async Task HostedPublication_PublishesWhenAProjectionHasCaughtUp()
    {
        await using var world = await CreateWorldAsync();
        using var publication = world.PublicationService();
        await publication.StartAsync(Ct);
        try
        {
            await EventuallyAsync(() => world.Commands.Count > 0);
            await world.Commands.WaitUntilQuietAsync(Ct);
            await world.CommitAsync(UseCase1, Planners, (Wall, "FireRating", PropertyRight.Read));
            await Task.Delay(TimeSpan.FromSeconds(1), Ct);
            RightsPublished(world).ShouldBe(0);

            world.Projections.ReportGuidelines(TestProgress.Guidelines(caughtUp: false, pending: 1));
            world.Projections.ReportGuidelines(TestProgress.Guidelines());

            await EventuallyAsync(() => RightsPublished(world) == 1);
        }
        finally
        {
            await publication.StopAsync(CancellationToken.None);
        }
    }

    /// <summary>A pair that failed is published again once its wait is over, without a signal.</summary>
    [Fact]
    public async Task HostedPublication_RetriesAFailedPairWhenItIsDue()
    {
        await using var world = await CreateWorldAsync();
        await world.CommitAsync(UseCase1, Planners, (Wall, "FireRating", PropertyRight.Read));
        world.Producer.CrashAfterAcknowledging = AccessEventKeys.ClassificationRights(UseCase1, Planners, Wall);

        using var publication = world.PublicationService();
        await publication.StartAsync(Ct);
        try
        {
            await EventuallyAsync(() => world.Producer.CrashAfterAcknowledging is null);
            RightsPublished(world).ShouldBe(0);

            await EventuallyAsync(() => RightsPublished(world) == 1, RightsPublicationProgress.FirstRetryDelay * 3);
        }
        finally
        {
            await publication.StopAsync(CancellationToken.None);
        }
    }

    /// <summary>The committed messages of the rights topic; 0 while it does not exist yet.</summary>
    private static int RightsPublished(AccessTopicWorld world)
    {
        try
        {
            return world.ReadTopic(AccessTopics.ClassificationRights).Count;
        }
        catch (KafkaException ex) when (ex.Error.Code == ErrorCode.Local_UnknownPartition)
        {
            return 0;
        }
    }

    /// <summary>Waits until <paramref name="condition"/> holds, checked every 200 ms; fails after <paramref name="timeout"/>, 20 s by default.</summary>
    private static async Task EventuallyAsync(Func<bool> condition, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(20));
        while (!condition())
        {
            (DateTime.UtcNow < deadline).ShouldBeTrue("The condition did not hold in time.");
            await Task.Delay(200, Ct);
        }
    }

    /// <summary>
    /// After a commit the topic ends at the last offset + 2, behind the commit marker: recorded from the
    /// offsets, without asking the broker, and what a read_committed reader sees.
    /// </summary>
    [Fact]
    public async Task Publish_RecordsTheEndAfterTheCommitFromTheOffsets()
    {
        await using var world = await CreateWorldAsync();
        await world.CommitAsync(UseCase1, Planners, (Wall, "FireRating", PropertyRight.Read), (Door, "Width", PropertyRight.Read));
        await world.PublishAsync();
        await world.CommitAsync(UseCase1, Planners, (Wall, "FireRating", PropertyRight.Write));

        await world.PublishAsync(checkTopic: false);

        // The door and the wall at 0-1 and the marker at 2, then the door's tombstone and the wall at 3-4 and the marker at 5.
        var recorded = (await world.PositionAsync(AccessTopics.ClassificationRights)).NextOffset;
        recorded.ShouldBe(6);
        (await world.CommittedEndSettledAsync(AccessTopics.ClassificationRights)).ShouldBe(recorded);
    }

    /// <summary>
    /// Publications right after each other compare nothing with the broker: the first message of each
    /// transaction lands where the record says, as the broker writes the marker of the one before first.
    /// </summary>
    [Fact]
    public async Task PublicationsRightAfterEachOther_ReadNothingBack()
    {
        await using var world = await CreateWorldAsync();
        await world.AddGroupAsync(Planners, "/Planners");
        await world.CommitAsync(UseCase1, Planners, (Wall, "FireRating", PropertyRight.Read));
        await world.PublishAsync();
        var reads = world.Reader.Reads;

        foreach (var right in new[] { PropertyRight.Write, PropertyRight.Read, PropertyRight.Write })
        {
            await world.CommitAsync(UseCase1, Planners, (Wall, "FireRating", right));
            await world.AddGroupAsync(Guid.NewGuid(), $"/Group{right}{Guid.NewGuid():N}");
            await world.PublishAsync(checkTopic: false);
        }

        world.Reader.Reads.ShouldBe(reads);
        (await world.PositionAsync(AccessTopics.ClassificationRights)).NextOffset.ShouldBe(8);
        (await world.PositionAsync(AccessTopics.UserGroups)).NextOffset.ShouldBe(8);
        var consumer = await world.StartConsumerAsync("a");
        await world.WaitUntilConvergedAsync(consumer);
    }

    /// <summary>A topic recreated while the service runs shows in the offset of the next message sent: the transaction is aborted and the topic read back.</summary>
    [Fact]
    public async Task TopicRecreatedWhileTheServiceRuns_IsFoundAtTheNextSendAndReadBack()
    {
        await using var world = await CreateWorldAsync();
        await world.CommitAsync(UseCase1, Planners, (Wall, "FireRating", PropertyRight.Read), (Door, "Width", PropertyRight.Read));
        await world.PublishAsync();

        await world.RecreateTopicAsync(AccessTopics.ClassificationRights);
        await world.CommitAsync(UseCase1, Planners, (Wall, "FireRating", PropertyRight.Write), (Door, "Width", PropertyRight.Read));
        await world.PublishAsync(checkTopic: false);

        // The wall went to offset 0, not 3: aborted; read back, the empty topic gets everything.
        world.ReadTopic(AccessTopics.ClassificationRights).Select(r => r.Key).ShouldBe([
            AccessEventKeys.ClassificationRights(UseCase1, Planners, Door),
            AccessEventKeys.ClassificationRights(UseCase1, Planners, Wall)]);
        var position = await world.PositionAsync(AccessTopics.ClassificationRights);
        position.TopicId.ShouldBe(await world.TopicIdAsync(AccessTopics.ClassificationRights));
        (await world.CommittedEndSettledAsync(AccessTopics.ClassificationRights)).ShouldBe(position.NextOffset);
        var consumer = await world.StartConsumerAsync("a");
        await world.WaitUntilConvergedAsync(consumer);
    }

    [Fact]
    public async Task DriftedTopicSettings_AreSetBack()
    {
        await using var world = await CreateWorldAsync();
        await world.CommitAsync(UseCase1, Planners, (Wall, "FireRating", PropertyRight.Read));
        await world.PublishAsync();

        await world.SetTopicConfigAsync(AccessTopics.ClassificationRights, "segment.ms", "60000");
        await world.SetTopicConfigAsync(AccessTopics.UserGroups, "cleanup.policy", "delete");
        await world.PublishAsync();

        (await world.DescribeTopicAsync(AccessTopics.ClassificationRights)).Configs["segment.ms"].ShouldBe(AccessTopics.Configs["segment.ms"]);
        (await world.DescribeTopicAsync(AccessTopics.UserGroups)).Configs["cleanup.policy"].ShouldBe("compact");
    }

    [Fact]
    public async Task ConsumerAttachingLater_RebuildsTheCurrentState()
    {
        await using var world = await CreateWorldAsync();
        await world.CommitAsync(UseCase1, Planners, (Wall, "FireRating", PropertyRight.Read), (Door, "Width", PropertyRight.Read));
        await world.PublishAsync();
        await world.CommitAsync(UseCase1, Planners, (Wall, "FireRating", PropertyRight.Write));
        await world.CommitAsync(UseCase1, Facility, (Slab, "Depth", PropertyRight.Read));
        await world.PublishAsync();

        var consumer = await world.StartConsumerAsync("late");
        await world.WaitUntilConvergedAsync(consumer);

        // The door, granted and revoked before, is read and deleted by its tombstone. The hooks report
        // only real changes: in one batch the door comes and goes without one, in two it is upserted
        // and deleted.
        (await consumer.RightsAsync()).ShouldNotContain(r => r.Classification == Door);
        var door = $"{Planners}/{Door}";
        consumer.Deleted.ShouldAllBe(d => d == door);
        consumer.Deleted.Count.ShouldBe(consumer.Upserted.Count(u => u == door));
        world.ReadTopic(AccessTopics.ClassificationRights).Single(r => r.Key == AccessEventKeys.ClassificationRights(UseCase1, Planners, Door) && r.Tombstone)
            .EventType.ShouldBe(AccessEventTypes.ClassificationRightsDeleted);
    }

    [Fact]
    public async Task ProducerDatabaseRestoredFromABackup_TheDatabaseStateIsPublishedAgain()
    {
        await using var world = await CreateWorldAsync();
        await world.CommitAsync(UseCase1, Planners, (Wall, "FireRating", PropertyRight.Read), (Door, "Width", PropertyRight.Read));
        await world.CommitAsync(UseCase1, Facility, (Slab, "Depth", PropertyRight.Read));
        await world.PublishAsync();
        var consumer = await world.StartConsumerAsync("a");
        using var naive = world.StartNaiveConsumer();
        await world.WaitUntilConvergedAsync(consumer);
        await world.BackUpProducerAsync();

        // After the backup: the wall changed, the door revoked, Facility granted a wall; the consumers follow.
        await world.CommitAsync(UseCase1, Planners, (Wall, "FireRating", PropertyRight.Write));
        await world.CommitAsync(UseCase1, Facility, (Slab, "Depth", PropertyRight.Read), (Wall, "FireRating", PropertyRight.Read));
        await world.PublishAsync();
        await world.WaitUntilConvergedAsync(consumer);
        var end = (await world.PositionAsync(AccessTopics.ClassificationRights)).NextOffset;

        await world.RestoreProducerAsync();
        await world.PublishAsync();

        // The topic is ahead of the restored database: what differs goes again, a tombstone for what the database lacks, in one transaction.
        world.ReadTopic(AccessTopics.ClassificationRights).Where(r => r.Offset >= end).Select(r => (r.EventType, r.Key)).ShouldBe(
        [
            (AccessEventTypes.ClassificationRightsUpserted, AccessEventKeys.ClassificationRights(UseCase1, Planners, Door)),
            (AccessEventTypes.ClassificationRightsUpserted, AccessEventKeys.ClassificationRights(UseCase1, Planners, Wall)),
            (AccessEventTypes.ClassificationRightsDeleted, AccessEventKeys.ClassificationRights(UseCase1, Facility, Wall)),
        ], ignoreOrder: true);
        await world.WaitUntilConvergedAsync(consumer);
        consumer.Deleted.ShouldBe([$"{Planners}/{Door}", $"{Facility}/{Wall}"]);
        await world.WaitUntilConvergedAsync(naive);
        await world.AssertReplayConvergesAsync();
    }

    [Fact]
    public async Task TopicRecreatedWhileTheConsumerIsOffline_TheProducerPublishesItsStateAndTheConsumerRebuilds()
    {
        await using var world = await CreateWorldAsync();
        await world.CommitAsync(UseCase1, Planners, (Wall, "FireRating", PropertyRight.Read), (Door, "Width", PropertyRight.Read));
        await world.PublishAsync();
        var consumer = await world.StartConsumerAsync("a");
        await world.WaitUntilConvergedAsync(consumer);
        await consumer.StopAsync();

        await world.DeleteTopicAsync(AccessTopics.ClassificationRights);
        await world.CommitAsync(UseCase1, Planners, (Wall, "FireRating", PropertyRight.Read));
        await world.CommitAsync(UseCase2, Planners, (Slab, "Depth", PropertyRight.Read));
        await world.PublishAsync();

        await world.StartConsumerAsync("a");
        // The door was revoked while the topic was gone; the rebuild no longer finds it and deletes it.
        await world.WaitUntilConvergedAsync(consumer);
        consumer.Deleted.ShouldBe([$"{Planners}/{Door}"]);
        await world.AssertReplayConvergesAsync();
    }

    [Fact]
    public async Task TopicRecreatedWhileTheConsumerRuns_TheConsumerRebuilds()
    {
        await using var world = await CreateWorldAsync();
        await world.CommitAsync(UseCase1, Planners, (Wall, "FireRating", PropertyRight.Read), (Door, "Width", PropertyRight.Read));
        await world.PublishAsync();
        var consumer = await world.StartConsumerAsync("a");
        await world.WaitUntilConvergedAsync(consumer);

        // The new topic ends before the consumer's position: auto.offset.reset=error restarts it.
        await world.DeleteTopicAsync(AccessTopics.ClassificationRights);
        await world.CommitAsync(UseCase1, Planners, (Wall, "FireRating", PropertyRight.Read));
        await world.PublishAsync();

        await world.WaitUntilConvergedAsync(consumer);
        consumer.Deleted.ShouldBe([$"{Planners}/{Door}"]);
    }

    /// <summary>
    /// The broker restored from an older backup while the consumer is offline, keeping the topic id
    /// (simulated by giving the checkpoint the id of the truncated topic): the checkpoint lies past the
    /// end of the topic, so the consumer rebuilds.
    /// </summary>
    [Fact]
    public async Task TopicLostMessagesWhileTheConsumerIsOffline_TheConsumerRebuilds()
    {
        await using var world = await CreateWorldAsync();
        await world.CommitAsync(UseCase1, Planners, (Wall, "FireRating", PropertyRight.Read), (Door, "Width", PropertyRight.Read));
        await world.PublishAsync();
        await world.CommitAsync(UseCase1, Facility, (Slab, "Depth", PropertyRight.Read));
        await world.PublishAsync();
        foreach (var i in Enumerable.Range(1, 6))
        {
            await world.CommitAsync(UseCase1, Planners, (Wall, "FireRating", i % 2 == 0 ? PropertyRight.Read : PropertyRight.Write), (Door, "Width", PropertyRight.Read));
            await world.PublishAsync();
        }
        var consumer = await world.StartConsumerAsync("a");
        await world.WaitUntilConvergedAsync(consumer);
        await consumer.StopAsync();
        var checkpoint = (await consumer.CheckpointAsync(AccessTopics.ClassificationRights))!.NextOffset;

        await world.CommitAsync(UseCase1, Facility);
        await world.TruncateTopicAsync(AccessTopics.ClassificationRights, keep: 3);
        await world.CommitAsync(UseCase1, Planners, (Wall, "FireRating", PropertyRight.Write), (Door, "Width", PropertyRight.Write));
        await world.PublishAsync();
        await consumer.SetCheckpointAsync(AccessTopics.ClassificationRights, checkpoint, await world.TopicIdAsync(AccessTopics.ClassificationRights));
        // The three restored messages, then a transaction with the wall, the door and a tombstone for the slab.
        (await world.PositionAsync(AccessTopics.ClassificationRights)).NextOffset.ShouldBe(7);
        checkpoint.ShouldBeGreaterThan(7);

        await world.StartConsumerAsync("a");

        await world.WaitUntilConvergedAsync(consumer);
        consumer.Deleted.ShouldBe([$"{Facility}/{Slab}"]);
        await world.AssertReplayConvergesAsync();
    }

    [Fact]
    public async Task AcknowledgementLost_TheTransactionIsAbortedAndSentAgain()
    {
        await using var world = await CreateWorldAsync();
        await world.CommitAsync(UseCase1, Planners, (Wall, "FireRating", PropertyRight.Read), (Door, "Width", PropertyRight.Read));
        await world.PublishAsync();
        var consumer = await world.StartConsumerAsync("a");
        await world.WaitUntilConvergedAsync(consumer);

        await world.CommitAsync(UseCase1, Planners, (Wall, "FireRating", PropertyRight.Write), (Door, "Width", PropertyRight.Read));
        world.Producer.CrashAfterAcknowledging = AccessEventKeys.ClassificationRights(UseCase1, Planners, Wall);
        await Should.ThrowAsync<InvalidOperationException>(() => world.PublishAsync());
        await world.PublishAsync();

        // The aborted transaction stays invisible: the first transaction, then the change once.
        world.ReadTopic(AccessTopics.ClassificationRights).Select(r => r.Key).ShouldBe([
            AccessEventKeys.ClassificationRights(UseCase1, Planners, Door),
            AccessEventKeys.ClassificationRights(UseCase1, Planners, Wall),
            AccessEventKeys.ClassificationRights(UseCase1, Planners, Wall)]);
        await world.WaitUntilConvergedAsync(consumer);
        await world.AssertReplayConvergesAsync();
    }

    [Fact]
    public async Task ProducerFencedWhileSending_RecordsNothing_AndTheNextCycleReadsTheTopicBackWithANewProducer()
    {
        await using var world = await CreateWorldAsync();
        await world.CommitAsync(UseCase1, Planners, (Wall, "FireRating", PropertyRight.Read), (Door, "Width", PropertyRight.Read));
        await world.PublishAsync();
        var consumer = await world.StartConsumerAsync("a");
        await world.WaitUntilConvergedAsync(consumer);
        var recorded = (await world.PositionAsync(AccessTopics.ClassificationRights)).NextOffset;

        await world.CommitAsync(UseCase1, Planners, (Wall, "FireRating", PropertyRight.Write), (Door, "Width", PropertyRight.Write));
        IDisposable? fencing = null;
        world.Producer.BeforeSend = key =>
        {
            if (key == AccessEventKeys.ClassificationRights(UseCase1, Planners, Wall))
            {
                world.Producer.BeforeSend = null;
                fencing = world.FenceProducer(AccessTopics.ClassificationRights);
            }
            return Task.CompletedTask;
        };
        await Should.ThrowAsync<TransactionOutcomeUnknownException>(() => world.PublishAsync(checkTopic: false));
        fencing.ShouldNotBeNull().Dispose();

        (await world.PositionAsync(AccessTopics.ClassificationRights)).NextOffset.ShouldBe(recorded);

        // The next cycle checks the topic first, with a new producer.
        await world.PublishAsync();

        world.ReadTopic(AccessTopics.ClassificationRights).Select(r => r.Key).ShouldBe([
            AccessEventKeys.ClassificationRights(UseCase1, Planners, Door),
            AccessEventKeys.ClassificationRights(UseCase1, Planners, Wall),
            AccessEventKeys.ClassificationRights(UseCase1, Planners, Door),
            AccessEventKeys.ClassificationRights(UseCase1, Planners, Wall)]);
        await world.WaitUntilConvergedAsync(consumer);
        await world.AssertReplayConvergesAsync();
    }

    [Fact]
    public async Task TwoPublicationsAtOnce_OnlyOneSendsAndTheOrderHolds()
    {
        await using var world = await CreateWorldAsync();
        foreach (var i in Enumerable.Range(1, 20))
            await world.CommitAsync(new Guid(i, 0, 0, new byte[8]), Planners, (Wall, "FireRating", PropertyRight.Read));
        world.Producer.Delay = TimeSpan.FromMilliseconds(25);

        var calls = await Task.WhenAll(world.PublishRightsAsync(), world.PublishRightsAsync());

        calls.Count(published => published).ShouldBe(1);
        world.ReadTopic(AccessTopics.ClassificationRights).Count.ShouldBe(20);
        (await world.PositionAsync(AccessTopics.ClassificationRights)).NextOffset.ShouldBe(21);
        var consumer = await world.StartConsumerAsync("a");
        await world.WaitUntilConvergedAsync(consumer);
    }

    [Fact]
    public async Task ReplayFromOffsetZero_GivesTheStateAfterAnyHistory()
    {
        await using var world = await CreateWorldAsync();
        await world.CommitAsync(UseCase1, Planners, (Wall, "FireRating", PropertyRight.Read), (Door, "Width", PropertyRight.Read));
        await world.PublishAsync();
        await world.CommitAsync(UseCase1, Planners);
        await world.PublishAsync();
        await world.CommitAsync(UseCase1, Planners, (Door, "Width", PropertyRight.Write));
        await world.CommitAsync(UseCase2, Facility, (Slab, "Depth", PropertyRight.Read), (Slab, "Thickness", PropertyRight.Write));
        await world.PublishAsync();

        using var naive = world.StartNaiveConsumer();
        await world.AssertReplayConvergesAsync();
        await world.WaitUntilConvergedAsync(naive);
    }

    [Fact]
    public async Task UserGroups_FirstPublish_TheConsumerGetsThemAndTheirTombstone()
    {
        await using var world = await CreateWorldAsync();
        await world.AddGroupAsync(Planners, "/Planners");
        await world.AddGroupAsync(Facility, "/Facility");
        await world.PublishAsync();
        var consumer = await world.StartConsumerAsync("a");
        await world.WaitUntilConvergedAsync(consumer);

        await world.RemoveGroupAsync(Facility);
        await world.PublishAsync();

        await world.WaitUntilConvergedAsync(consumer);
        consumer.Deleted.ShouldBe([Facility.ToString()]);
    }

    [Fact]
    public async Task UserGroups_ProducerDatabaseRestoredFromABackup_TheGroupCreatedAfterItGetsATombstone()
    {
        await using var world = await CreateWorldAsync();
        await world.AddGroupAsync(Planners, "/Planners");
        await world.PublishAsync();
        var consumer = await world.StartConsumerAsync("a");
        await world.WaitUntilConvergedAsync(consumer);
        await world.BackUpProducerAsync();
        await world.AddGroupAsync(Lighting, "/Lighting");
        await world.PublishAsync();
        await world.WaitUntilConvergedAsync(consumer);

        await world.RestoreProducerAsync();
        await world.PublishAsync();

        world.ReadTopic(AccessTopics.UserGroups).Select(r => (r.EventType, r.Key, r.Tombstone)).ShouldBe(
        [
            (AccessEventTypes.UserGroupUpserted, AccessEventKeys.UserGroup(Planners), false),
            (AccessEventTypes.UserGroupUpserted, AccessEventKeys.UserGroup(Lighting), false),
            (AccessEventTypes.UserGroupDeleted, AccessEventKeys.UserGroup(Lighting), true),
        ]);
        await world.WaitUntilConvergedAsync(consumer);
        consumer.Deleted.ShouldBe([Lighting.ToString()]);
        await world.AssertReplayConvergesAsync();
    }

    [Fact]
    public async Task UserGroups_TopicRecreatedWhileTheConsumerIsOffline_TheConsumerRebuildsItAndKeepsTheRights()
    {
        await using var world = await CreateWorldAsync();
        await world.AddGroupAsync(Planners, "/Planners");
        await world.AddGroupAsync(Facility, "/Facility");
        await world.CommitAsync(UseCase1, Facility, (Wall, "FireRating", PropertyRight.Read));
        await world.PublishAsync();
        var consumer = await world.StartConsumerAsync("a");
        await world.WaitUntilConvergedAsync(consumer);
        await consumer.StopAsync();

        await world.DeleteTopicAsync(AccessTopics.UserGroups);
        await world.RemoveGroupAsync(Facility);
        await world.PublishAsync();

        await world.StartConsumerAsync("a");
        await world.WaitUntilConvergedAsync(consumer);
        consumer.Deleted.ShouldBe([Facility.ToString()]);
        // The rights topic is not rebuilt; its rights of Facility stay until their own messages say otherwise.
        (await consumer.RightsAsync()).ShouldNotBeEmpty();
        await world.AssertReplayConvergesAsync();
    }

    private async Task<AccessTopicWorld> CreateWorldAsync()
    {
        if (_fixture.SkipReason is not null)
            Assert.Skip(_fixture.SkipReason);
        return await AccessTopicWorld.CreateAsync(_fixture);
    }
}
