// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Collections.Concurrent;
using System.Text;
using Confluent.Kafka;
using Confluent.Kafka.Admin;
using Gaeco.Access.Projection.Entities;
using Gaeco.Access.Projection.Internal;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Xunit;
using Gaeco.Access.Contracts;
using static Gaeco.Access.Projection.Tests.TestEvents;

namespace Gaeco.Access.Projection.Tests;

/// <summary>The reader against a real broker with transactions, and PostgreSQL. Two topics: the tests of this class run one by one.</summary>
public sealed class AccessProjectionKafkaTests(Containers containers) : IAsyncLifetime
{
    /// <summary>What the reader logs while an empty topic is kept from replacing the rows.</summary>
    private const string HoldMessage = "holds no message";

    private const string Rights = AccessTopics.ClassificationRights;
    private const string Groups = AccessTopics.UserGroups;

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(90);

    /// <summary>A timestamp older than the topics' <c>delete.retention.ms</c> of 7 days.</summary>
    private static readonly DateTimeOffset BeyondRetention = DateTimeOffset.UtcNow.AddDays(-8);

    private readonly string _connectionString = containers.SkipReason is null ? containers.NewDatabase() : "";
    private readonly string _group = $"group_{Guid.NewGuid():N}";
    private readonly List<IHost> _hosts = [];
    private IHost? _host;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private HandlerLog Log { get; } = new();

    private LogCapture Logs { get; } = new();

    private AccessProjectionProgress Progress => _host!.Services.GetRequiredService<IAccessProjectionProgress>().Current;

    private AccessTopicProgress RightsProgress => Progress.Topics[Rights];

    public async ValueTask InitializeAsync()
    {
        if (containers.SkipReason is not null)
            return;
        foreach (var topic in new[] { Rights, Groups })
        {
            await DeleteTopicAsync(topic);
            await CreateTopicAsync(topic);
        }
        await using var db = NewDb();
        await db.Database.EnsureCreatedAsync(Ct);
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var host in _hosts)
        {
            await host.StopAsync(CancellationToken.None);
            host.Dispose();
        }
    }

    [Fact]
    public async Task AbortedTransaction_StaysInvisible()
    {
        containers.SkipWithoutDocker();
        await StartAsync();

        await SendAsync(Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read)));
        await SendAsync(abort: true, Upsert(UseCase1, Planners, Door, Right(Width, AccessRights.Read)), Delete(UseCase1, Planners, Wall), Group(Planners, "/Planners"));
        await SendAsync(Upsert(UseCase1, Planners, Slab, Right(Width, AccessRights.Read)));

        await WaitUntilAsync([$"U1 P {Slab} {Width}=Read", $"U1 P {Wall} {FireRating}=Read"]);
        Assert.Empty(Log.Of<ClassificationRightsDeletedChange>());
        Assert.DoesNotContain(Door, Log.Of<ClassificationRightsUpsertedChange>().Select(c => c.ClassificationIdentifier));
        Assert.Empty(await GroupsAsync());
    }

    [Fact]
    public async Task OneTransactionOverBothTopics_IsAppliedPerTopic_AndTombstonesDelete()
    {
        containers.SkipWithoutDocker();
        await StartAsync();
        await SendAsync(Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read)), Group(Planners, "/Planners"),
            Upsert(UseCase1, Facility, Wall, Right(FireRating, AccessRights.Write)), Group(Facility, "/Facility"));
        await WaitUntilAsync([$"U1 F {Wall} {FireRating}=Write", $"U1 P {Wall} {FireRating}=Read"], ["/Facility", "/Planners"]);
        Assert.All(Log.Batches, b => Assert.True(b.UpsertedClassificationRights.Count == 0 || b.UpsertedUserGroups.Count == 0));

        await SendAsync(Delete(UseCase1, Facility, Wall), GroupDeleted(Facility));

        await WaitUntilAsync([$"U1 P {Wall} {FireRating}=Read"], ["/Planners"]);
        Assert.Equal([Facility], Log.Of<ClassificationRightsDeletedChange>().Select(c => c.UserGroupId));
        Assert.Equal([Facility], Log.Of<UserGroupDeletedChange>().Select(c => c.UserGroupId));
    }

    [Fact]
    public async Task UnknownEventType_IsSkippedQuietly()
    {
        containers.SkipWithoutDocker();
        await StartAsync();

        await SendRawAsync(Rights, AccessEventKeys.ClassificationRights(UseCase1, Planners, Wall), "ClassificationRightsMerged", "{}");
        await SendRawAsync(Groups, AccessEventKeys.UserGroup(Planners), "UserGroupMoved", "{}");
        await SendAsync(Upsert(UseCase1, Planners, Door, Right(Width, AccessRights.Read)));

        await WaitUntilAsync([$"U1 P {Door} {Width}=Read"]);
        Assert.DoesNotContain(Logs.Messages, m => m.Contains("Skipping", StringComparison.Ordinal));
    }

    [Fact]
    public async Task UndecodableMessage_IsSkipped_ReaderContinues()
    {
        containers.SkipWithoutDocker();
        await StartAsync();
        var wallKey = AccessEventKeys.ClassificationRights(UseCase1, Planners, Wall);

        await SendRawAsync(Rights, wallKey, AccessEventTypes.ClassificationRightsUpserted, "not json");
        await SendRawAsync(Rights, "no/key", AccessEventTypes.ClassificationRightsUpserted, "{}");
        // A type and a key of a newer contract version: skipped quietly.
        await SendRawAsync(Rights, "no/key", "ClassificationRightsMerged", "{}");
        await SendRawAsync(Rights, wallKey, AccessEventTypes.UserGroupUpserted, "{\"Path\":\"/Planners\"}");
        await SendRawAsync(Rights, AccessEventKeys.UserGroup(Planners), AccessEventTypes.UserGroupUpserted, "{\"Path\":\"/Planners\"}");
        await SendRawAsync(Groups, AccessEventKeys.UserGroup(Planners), AccessEventTypes.UserGroupUpserted, "{\"Name\":\"Planners\"}");
        await SendRawAsync(Rights, $"{Guid.Empty}/{Planners}/{Wall}", AccessEventTypes.ClassificationRightsUpserted, "{}");
        await SendAsync(Upsert(UseCase1, Planners, Door, Right(Width, AccessRights.Read)));

        await WaitUntilAsync([$"U1 P {Door} {Width}=Read"]);
        Assert.Equal(5, Logs.Messages.Count(m => m.StartsWith($"Skipping {Rights} [[0]] @", StringComparison.Ordinal)));
        Assert.Equal(1, Logs.Messages.Count(m => m.StartsWith($"Skipping {Groups} [[0]] @", StringComparison.Ordinal)));
        Assert.Contains(Logs.Messages, m => m.Contains("(UserGroupUpserted, key " + AccessEventKeys.UserGroup(Planners) + "): UserGroupUpserted is no event of " + Rights, StringComparison.Ordinal));
        Assert.Contains(Logs.Messages, m => m.Contains("A user group without a Path", StringComparison.Ordinal));
    }

    [Fact]
    public async Task KeyNotBodyId_IsSkipped()
    {
        containers.SkipWithoutDocker();
        await StartAsync();
        var key = AccessEventKeys.ClassificationRights(UseCase1, Planners, Wall);

        await SendRawAsync(Rights, key, AccessEventTypes.ClassificationRightsUpserted, Json(Upsert(UseCase1, Facility, Wall, Right(FireRating, AccessRights.Read))));
        await SendAsync(Upsert(UseCase1, Planners, Door, Right(Width, AccessRights.Read)));

        await WaitUntilAsync([$"U1 P {Door} {Width}=Read"]);
        Assert.Contains(Logs.Messages, m => m.Contains($"key {key}): The body names use case {UseCase1}, user group {Facility}", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Rebuild_OverUncompactedHistory_EmitsOnlyNetChanges()
    {
        containers.SkipWithoutDocker();
        // Deleted and recreated, changed and changed back: the topic keeps it all until compaction.
        await SendAsync(Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read)), Upsert(UseCase1, Planners, Door, Right(Width, AccessRights.Read)), Group(Planners, "/Planners"));
        await SendAsync(Delete(UseCase1, Planners, Wall), GroupDeleted(Planners));
        await SendAsync(Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read)), Group(Planners, "/Planners"));
        await SendAsync(Upsert(UseCase1, Planners, Door, Right(Width, AccessRights.Write)));
        await SendAsync(Upsert(UseCase1, Planners, Door, Right(Width, AccessRights.Read)));
        await StartAsync();
        await WaitUntilAsync([$"U1 P {Door} {Width}=Read", $"U1 P {Wall} {FireRating}=Read"], ["/Planners"]);
        Assert.Equal([(Door, true), (Wall, true)], Log.Of<ClassificationRightsUpsertedChange>().Select(c => (c.ClassificationIdentifier, c.IsNew)));
        Assert.Equal([("/Planners", true)], Log.Of<UserGroupUpsertedChange>().Select(c => (c.Path, c.IsNew)));
        Assert.Empty(Log.Of<ClassificationRightsDeletedChange>());
        Assert.Empty(Log.Of<UserGroupDeletedChange>());
        await StopAsync();

        // Another topic id: the next start reads all of it again.
        await ExecuteAsync("UPDATE access_checkpoint SET topic_id = 'another'");
        await SendAsync(Upsert(UseCase1, Planners, Slab, Right(Width, AccessRights.Read)), Delete(UseCase1, Planners, Door), Group(Facility, "/Facility"));
        Log.Clear();
        await StartAsync();

        await WaitUntilAsync([$"U1 P {Slab} {Width}=Read", $"U1 P {Wall} {FireRating}=Read"], ["/Facility", "/Planners"]);
        Assert.Equal(2, Log.Batches.Count);
        Assert.Equal([(Slab, true)], Log.Of<ClassificationRightsUpsertedChange>().Select(c => (c.ClassificationIdentifier, c.IsNew)));
        Assert.Equal([Door], Log.Of<ClassificationRightsDeletedChange>().Select(c => c.ClassificationIdentifier));
        Assert.Equal([("/Facility", true)], Log.Of<UserGroupUpsertedChange>().Select(c => (c.Path, c.IsNew)));
    }

    [Fact]
    public async Task CrashMidRebuild_ThenRestart_EmitsTheCorrectNetChanges()
    {
        containers.SkipWithoutDocker();
        await SendAsync(Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read)), Upsert(UseCase1, Planners, Door, Right(Width, AccessRights.Read)));
        await StartAsync();
        await WaitUntilAsync([$"U1 P {Door} {Width}=Read", $"U1 P {Wall} {FireRating}=Read"]);
        await StopAsync();
        await ExecuteAsync("UPDATE access_checkpoint SET topic_id = 'another'");
        await SendAsync(Upsert(UseCase1, Planners, Slab, Right(Width, AccessRights.Read)), Delete(UseCase1, Planners, Wall));
        Log.Clear();

        // The end of the rebuild fails once; the reader restarts and resumes the rebuild.
        Log.FailuresLeft = 1;
        await StartAsync();

        await WaitUntilAsync([$"U1 P {Door} {Width}=Read", $"U1 P {Slab} {Width}=Read"]);
        Assert.Equal([Slab], Log.Of<ClassificationRightsUpsertedChange>().Select(c => c.ClassificationIdentifier));
        Assert.Equal([Wall], Log.Of<ClassificationRightsDeletedChange>().Select(c => c.ClassificationIdentifier));
        Assert.Contains(Logs.Messages, m => m.Contains("restarting in 1 s", StringComparison.Ordinal));
        Assert.Null(Progress.LastError);
        // The failed call's writes were rolled back.
        var handled = await HandledAsync();
        Assert.Equal([Wall], handled.Where(h => h.Hook == "RightsDeleted").Select(h => h.Key));
        Assert.Single(handled, h => h.Key == Slab);
    }

    [Fact]
    public async Task TwoReaders_OnOneDatabase_NoDoubleHooks()
    {
        containers.SkipWithoutDocker();
        await StartAsync();
        var second = await StartHostAsync();
        var classifications = Classifications(20);

        foreach (var classification in classifications)
            await SendAsync(Upsert(UseCase1, Planners, classification, Right(Width, AccessRights.Read)));
        await SendAsync(Delete(UseCase1, Planners, classifications[0]));

        await WaitUntilAsync([.. classifications.Skip(1).Select(c => $"U1 P {c} {Width}=Read")]);
        await Task.Delay(TimeSpan.FromSeconds(2), Ct);
        var handled = await HandledAsync();
        Assert.Equal(classifications.Count + 1, handled.Count);
        Assert.Equal(classifications, handled.Where(h => h.Hook == "RightsUpserted").Select(h => h.Key).Order(StringComparer.Ordinal));
        Assert.Contains(Logs.Messages, m => m.Contains("Another reader moved the read position", StringComparison.Ordinal));
        Assert.False(second.Services.GetRequiredService<IAccessProjectionProgress>().Current.Rebuilding);
    }

    [Fact]
    public async Task RecreatedTopic_KeepsWhatComesBack_AndDeletesWhatIsGoneOnlyAtTheEnd()
    {
        containers.SkipWithoutDocker();
        var kept = Classifications(1200);
        var gone = Classifications(50, start: 1200);
        await StartAsync();
        await SendAsync([.. kept.Concat(gone).Select(c => Upsert(UseCase1, Planners, c, Right(Width, AccessRights.Read)))]);
        await WaitUntilCaughtUpAsync(kept.Count + gone.Count);
        var oldTopicId = (await CheckpointAsync(Rights)).TopicId;
        await StopAsync();

        await DeleteTopicAsync(Rights);
        await CreateTopicAsync(Rights);
        Log.Clear();

        // Watches the rights that come back: none may be missing at any time.
        using var watching = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var fewest = int.MaxValue;
        var watcher = Task.Run(async () =>
        {
            while (!watching.IsCancellationRequested)
            {
                await using var db = NewDb();
                var count = await db.Set<ProjectedClassificationRights>().CountAsync(r => kept.Contains(r.ClassificationIdentifier), CancellationToken.None);
                fewest = Math.Min(fewest, count);
                await Task.Delay(10, CancellationToken.None);
            }
        }, CancellationToken.None);
        // A deletion before the whole republish was applied would see fewer of it.
        var republishedAtDeletion = new ConcurrentBag<int>();
        Log.OnCall = async (db, call) =>
        {
            if (call.DeletedClassificationRights.Count > 0)
            {
                republishedAtDeletion.Add(await db.Database.SqlQueryRaw<int>(
                    "SELECT count(*)::int AS \"Value\" FROM access_classification_rights WHERE properties ->> {0} = 'Write'", Width).SingleAsync(CancellationToken.None));
            }
        };

        await StartAsync();
        await WaitForLogAsync(HoldMessage);
        Assert.Equal(new AccessTopicProgress { Rebuilding = true }, RightsProgress);

        // The AccessService republishes in one transaction, read in several batches.
        await SendAsync([.. kept.Select(c => Upsert(UseCase1, Planners, c, Right(Width, AccessRights.Write)))]);
        await WaitUntilCaughtUpAsync(kept.Count);
        watching.Cancel();
        await watcher;

        Assert.Equal(kept.Count, fewest);
        Assert.Equal(gone, Log.Of<ClassificationRightsDeletedChange>().Select(c => c.ClassificationIdentifier));
        Assert.NotEmpty(republishedAtDeletion);
        Assert.All(republishedAtDeletion, count => Assert.Equal(kept.Count, count));
        Assert.Equal(kept, Log.Of<ClassificationRightsUpsertedChange>().Where(c => !c.IsNew).Select(c => c.ClassificationIdentifier));
        var checkpoint = await CheckpointAsync(Rights);
        Assert.NotEqual(oldTopicId, checkpoint.TopicId);
        Assert.False(checkpoint.Rebuilding);
        Assert.Equal(new AccessTopicProgress { CaughtUp = true, Position = checkpoint.NextOffset }, RightsProgress);
    }

    [Fact]
    public async Task RecreatedEmptyTopic_DeletesNothing_UntilTheServiceRepublishes()
    {
        containers.SkipWithoutDocker();
        await StartAsync();
        // Past the rebuild of the empty topics, so the hooks report in message order.
        await WaitUntilAsync([], []);
        await SendAsync(Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read)), Upsert(UseCase1, Planners, Door, Right(Width, AccessRights.Read)),
            Upsert(UseCase1, Planners, Slab, Right(Width, AccessRights.Read)));
        await WaitUntilAsync([$"U1 P {Door} {Width}=Read", $"U1 P {Slab} {Width}=Read", $"U1 P {Wall} {FireRating}=Read"]);
        await StopAsync();
        await DeleteTopicAsync(Rights);
        await CreateTopicAsync(Rights);

        await StartAsync();
        await WaitForLogAsync(HoldMessage);
        // An aborted transaction is no message either.
        await SendAsync(abort: true, Upsert(UseCase1, Planners, Beam, Right(Width, AccessRights.Read)));
        await Task.Delay(TimeSpan.FromSeconds(2), Ct);

        Assert.Equal(3, (await RightsAsync()).Count);
        Assert.Empty(Log.Of<ClassificationRightsDeletedChange>());
        Assert.Equal(new AccessTopicProgress { Rebuilding = true }, RightsProgress);
        Assert.True((await CheckpointAsync(Rights)).Rebuilding);

        await SendAsync(Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read)), Upsert(UseCase1, Planners, Door, Right(Width, AccessRights.Write)));

        await WaitUntilAsync([$"U1 P {Door} {Width}=Write", $"U1 P {Wall} {FireRating}=Read"]);
        Assert.Equal([Slab], Log.Of<ClassificationRightsDeletedChange>().Select(c => c.ClassificationIdentifier));
        Assert.Equal([(Wall, true), (Door, true), (Slab, true), (Door, false)],
            Log.Of<ClassificationRightsUpsertedChange>().Select(c => (c.ClassificationIdentifier, c.IsNew)));
    }

    [Fact]
    public async Task RecreatedTopicWithOnlyATombstone_IsNotEmpty()
    {
        containers.SkipWithoutDocker();
        await StartAsync();
        await SendAsync(Group(Planners, "/Planners"), Group(Facility, "/Facility"));
        await WaitUntilAsync([], ["/Facility", "/Planners"]);
        await StopAsync();

        await DeleteTopicAsync(Groups);
        await CreateTopicAsync(Groups);
        await SendAsync(GroupDeleted(Planners));
        await StartAsync();

        await WaitUntilAsync([], []);
        Assert.Equal([Planners, Facility], Log.Of<UserGroupDeletedChange>().Select(c => c.UserGroupId));
    }

    [Fact]
    public async Task TopicRecreatedWhileReading_IsRebuilt()
    {
        containers.SkipWithoutDocker();
        var old = Classifications(600);
        var fresh = Classifications(700, start: 1000);
        await SendAsync(Upsert(UseCase1, Planners, old[0], Right(Width, AccessRights.Read)));
        // Small fetches: the rest of the old topic waits in the broker while the reader is held.
        await StartAsync(o => o.ConfigureKafka = c => c.Set("queued.max.messages.kbytes", "1"));
        await WaitUntilAsync([$"U1 P {old[0]} {Width}=Read"]);
        var blocked = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        Log.OnCall = async (_, _) =>
        {
            blocked.TrySetResult();
            await release.Task;
        };
        await SendAsync([.. old.Skip(1).Select(c => Upsert(UseCase1, Planners, c, Right(Width, AccessRights.Read)))]);
        await blocked.Task.WaitAsync(Timeout, Ct);

        await DeleteTopicAsync(Rights);
        await CreateTopicAsync(Rights);
        await SendAsync([.. fresh.Select(c => Upsert(UseCase1, Planners, c, Right(Width, AccessRights.Write)))]);
        Log.OnCall = null;
        release.TrySetResult();

        // A fetch while the new topic is shorter than the read position fails and restarts the reader;
        // otherwise the reader reads on at the old position, and only a restart compares the topic id.
        await WaitForPositionAsync(701);
        await StopAsync();
        await StartAsync();

        await WaitUntilAsync([.. fresh.Select(c => $"U1 P {c} {Width}=Write")]);
        Assert.Contains(Logs.Messages, m => m.Contains("the topic was recreated", StringComparison.Ordinal));
        var deleted = Log.Of<ClassificationRightsDeletedChange>().Select(c => c.ClassificationIdentifier).ToList();
        Assert.Equal(deleted.Count, deleted.Distinct().Count());
        Assert.All(deleted, c => Assert.Contains(c, old));
        Assert.Contains(old[0], deleted);
    }

    [Fact]
    public async Task TopicDeleted_WhileCaughtUpAndIdle_KeepsTheRows_UntilTheTopicIsBack()
    {
        containers.SkipWithoutDocker();
        await StartAsync();
        await SendAsync(Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read)), Upsert(UseCase1, Planners, Door, Right(Width, AccessRights.Read)));
        await WaitUntilAsync([$"U1 P {Door} {Width}=Read", $"U1 P {Wall} {FireRating}=Read"]);

        await DeleteTopicAsync(Rights);

        // The client reports the topic gone once topic.metadata.propagation.max.ms (30 s) has passed.
        var deadline = DateTime.UtcNow + Timeout;
        while (RightsProgress != new AccessTopicProgress { Rebuilding = true, Position = RightsProgress.Position })
        {
            if (DateTime.UtcNow > deadline)
                Assert.Fail($"The reader did not notice the deleted topic: {RightsProgress}.");
            await Task.Delay(200, Ct);
        }
        Assert.Contains(Logs.Messages, m => m.Contains("An assigned topic is gone", StringComparison.Ordinal));
        Assert.False(Progress.CaughtUp);
        Assert.Equal(2, (await RightsAsync()).Count);

        await CreateTopicAsync(Rights);
        await SendAsync(Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read)));

        await WaitUntilAsync([$"U1 P {Wall} {FireRating}=Read"]);
        Assert.Equal([Door], Log.Of<ClassificationRightsDeletedChange>().Select(c => c.ClassificationIdentifier));
        Assert.Equal(2, Log.Of<ClassificationRightsUpsertedChange>().Count);
    }

    [Fact]
    public async Task TopicRecreatedEmpty_WhileIdle_KeepsTheRows_UntilTheServiceRepublishes()
    {
        containers.SkipWithoutDocker();
        await StartAsync();
        await SendAsync(Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read)), Upsert(UseCase1, Planners, Door, Right(Width, AccessRights.Read)));
        await WaitUntilAsync([$"U1 P {Door} {Width}=Read", $"U1 P {Wall} {FireRating}=Read"]);
        Log.Clear();

        await DeleteTopicAsync(Rights);
        await CreateTopicAsync(Rights);

        // The fetch at the old position is out of range.
        await WaitForLogAsync(HoldMessage);
        Assert.Contains(Logs.Messages, m => m.Contains("outside its partition", StringComparison.Ordinal));
        Assert.Equal(2, (await RightsAsync()).Count);
        Assert.Empty(Log.Batches);
        Assert.Equal(new AccessTopicProgress { Rebuilding = true }, RightsProgress);

        await SendAsync(Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read)));

        await WaitUntilAsync([$"U1 P {Wall} {FireRating}=Read"]);
        var call = Assert.Single(Log.Batches);
        Assert.Empty(call.UpsertedClassificationRights);
        Assert.Equal([Door], call.DeletedClassificationRights.Select(c => c.ClassificationIdentifier));
    }

    [Fact]
    public async Task TopicRecreatedShorter_WhileIdle_IsRebuilt()
    {
        containers.SkipWithoutDocker();
        await StartAsync();
        await SendAsync(Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read)), Upsert(UseCase1, Planners, Door, Right(Width, AccessRights.Read)),
            Upsert(UseCase1, Planners, Slab, Right(Width, AccessRights.Read)));
        await WaitUntilAsync([$"U1 P {Door} {Width}=Read", $"U1 P {Slab} {Width}=Read", $"U1 P {Wall} {FireRating}=Read"]);
        Log.Clear();

        await DeleteTopicAsync(Rights);
        await CreateTopicAsync(Rights);
        await SendAsync(Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read)));

        await WaitUntilAsync([$"U1 P {Wall} {FireRating}=Read"]);
        Assert.Contains(Logs.Messages, m => m.Contains("outside its partition", StringComparison.Ordinal));
        var call = Assert.Single(Log.Batches);
        Assert.Empty(call.UpsertedClassificationRights);
        Assert.Equal([Door, Slab], call.DeletedClassificationRights.Select(c => c.ClassificationIdentifier));
    }

    [Fact]
    public async Task TopicRecreatedLonger_WhileIdle_IsReadOnAtTheOldPosition_UntilTheReaderRestarts()
    {
        containers.SkipWithoutDocker();
        // After the failed fetch of the deleted topic, the client waits until the new one holds more than
        // the old position, and reads on there without an error.
        await StartAsync(o => o.ConfigureKafka = c => c.Set("fetch.error.backoff.ms", "10000"));
        await SendAsync(Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read)));
        await WaitUntilAsync([$"U1 P {Wall} {FireRating}=Read"]);
        Assert.Equal(2, RightsProgress.Position);

        await DeleteTopicAsync(Rights);
        await CreateTopicAsync(Rights);
        string[] fresh = [Beam, Door, Roof, Slab];
        await SendAsync([.. fresh.Select(c => Upsert(UseCase1, Planners, c, Right(Width, AccessRights.Read)))]);

        // The topic id is compared only when the reader assigns the topic.
        await WaitUntilAsync([$"U1 P {Roof} {Width}=Read", $"U1 P {Slab} {Width}=Read", $"U1 P {Wall} {FireRating}=Read"]);
        Log.Clear();

        await StopAsync();
        await StartAsync();

        await WaitUntilAsync([.. fresh.Select(c => $"U1 P {c} {Width}=Read")]);
        Assert.Contains(Logs.Messages, m => m.Contains("the topic was recreated", StringComparison.Ordinal));
        var call = Assert.Single(Log.Batches);
        Assert.Equal([Beam, Door], call.UpsertedClassificationRights.Select(c => c.ClassificationIdentifier).Order(StringComparer.Ordinal));
        Assert.Equal([Wall], call.DeletedClassificationRights.Select(c => c.ClassificationIdentifier));
    }

    [Fact]
    public async Task CaughtUp_WithoutWaitingForAnEmptyFetchAnswer()
    {
        containers.SkipWithoutDocker();
        // The broker holds an empty fetch for fetch.wait.max.ms (5 s); the end is known before.
        var quick = TimeSpan.FromSeconds(4.5);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await StartAsync();
        await WaitUntilAsync([], [], quick);
        Assert.InRange(clock.Elapsed, TimeSpan.Zero, quick);

        // How soon the broker answers a held fetch once messages arrive is up to the broker, not the reader.
        await SendAsync(Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read)));
        await WaitUntilAsync([$"U1 P {Wall} {FireRating}=Read"]);
        Assert.Equal(2, (await CheckpointAsync(Rights)).NextOffset);

        await SendAsync(Upsert(UseCase1, Planners, Door, Right(Width, AccessRights.Read)), Group(Planners, "/Planners"));
        await WaitUntilAsync([$"U1 P {Door} {Width}=Read", $"U1 P {Wall} {FireRating}=Read"], ["/Planners"]);
        Assert.Equal(4, (await CheckpointAsync(Rights)).NextOffset);
        Assert.Equal(2, (await CheckpointAsync(Groups)).NextOffset);

        // Stopping does not wait for the fetch the broker holds.
        clock.Restart();
        await StopAsync();
        Assert.InRange(clock.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task CleanStart_OnEmptyTopics_IsCaughtUpAtOnce()
    {
        containers.SkipWithoutDocker();
        await SendAsync(abort: true, Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read)));

        await StartAsync();

        await WaitUntilAsync([], []);
        Assert.Equal(new AccessTopicProgress { CaughtUp = true, Position = 2 }, RightsProgress);
        Assert.Equal(new AccessTopicProgress { CaughtUp = true }, Progress.Topics[Groups]);
        var checkpoint = await CheckpointAsync(Rights);
        Assert.Equal(2, checkpoint.NextOffset);
        Assert.NotNull(checkpoint.TopicId);
        Assert.False(checkpoint.Rebuilding);
        Assert.Equal(_group, checkpoint.ConsumerGroup);
        Assert.Empty(Log.Batches);
        Assert.DoesNotContain(Logs.Messages, m => m.Contains(HoldMessage, StringComparison.Ordinal));
    }

    [Fact]
    public async Task CleanStart_OnAMissingTopic_IsCaughtUp_AndReadsTheTopicOnceItExists()
    {
        containers.SkipWithoutDocker();
        await DeleteTopicAsync(Groups);

        await StartAsync();

        await WaitUntilAsync([], []);
        await using (var db = NewDb())
            Assert.DoesNotContain(await db.Set<AccessCheckpoint>().ToListAsync(Ct), c => c.Topic == Groups);

        await CreateTopicAsync(Groups);
        await SendAsync(Group(Planners, "/Planners"));
        await WaitUntilAsync([], ["/Planners"]);
    }

    [Fact]
    public async Task Restart_ResumesAtTheStoredPosition()
    {
        containers.SkipWithoutDocker();
        await StartAsync();
        await SendAsync(Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read)));
        await WaitUntilAsync([$"U1 P {Wall} {FireRating}=Read"]);
        await StopAsync();

        await SendAsync(Upsert(UseCase1, Planners, Door, Right(Width, AccessRights.Read)));
        await StartAsync();

        await WaitUntilAsync([$"U1 P {Door} {Width}=Read", $"U1 P {Wall} {FireRating}=Read"]);
        Assert.Equal([Wall, Door], Log.Of<ClassificationRightsUpsertedChange>().Select(c => c.ClassificationIdentifier));
        Assert.DoesNotContain(Logs.Messages, m => m.Contains("Rebuilding", StringComparison.Ordinal) && !m.Contains("no position is stored", StringComparison.Ordinal));
    }

    [Fact]
    public async Task UnreadMessagesOlderThanTheTombstoneRetention_Rebuild()
    {
        containers.SkipWithoutDocker();
        await StartAsync();
        await SendWrittenAtAsync(BeyondRetention.AddDays(-1), Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read)));
        await WaitUntilAsync([$"U1 P {Wall} {FireRating}=Read"]);
        await StopAsync();

        await SendWrittenAtAsync(BeyondRetention, Delete(UseCase1, Planners, Wall), Upsert(UseCase1, Planners, Door, Right(Width, AccessRights.Read)));
        await StartAsync();

        await WaitUntilAsync([$"U1 P {Door} {Width}=Read"]);
        await WaitForLogAsync($"Rebuilding the access projection from {Rights}: unread messages from 1 on are older than delete.retention.ms (604800000)");
        Assert.Contains(Logs.Messages, m => m.StartsWith("Access projection applied ", StringComparison.Ordinal) && m.Contains($"; written {Rights} ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task UnreadMessagesNewerThanTheTombstoneRetention_AreReadOn()
    {
        containers.SkipWithoutDocker();
        await StartAsync();
        await SendWrittenAtAsync(BeyondRetention, Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read)));
        await WaitUntilAsync([$"U1 P {Wall} {FireRating}=Read"]);
        await StopAsync();

        await SendAsync(Upsert(UseCase1, Planners, Door, Right(Width, AccessRights.Read)));
        await StartAsync();

        await WaitUntilAsync([$"U1 P {Door} {Width}=Read", $"U1 P {Wall} {FireRating}=Read"]);
        Assert.DoesNotContain(Logs.Messages, m => m.Contains("Rebuilding", StringComparison.Ordinal) && !m.Contains("no position is stored", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PositionAtTheEnd_IsReadOn_HoweverOldTheMessages()
    {
        containers.SkipWithoutDocker();
        await StartAsync();
        await SendWrittenAtAsync(BeyondRetention, Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read)));
        await WaitUntilAsync([$"U1 P {Wall} {FireRating}=Read"]);
        await StopAsync();

        await StartAsync();

        await WaitUntilAsync([$"U1 P {Wall} {FireRating}=Read"]);
        Assert.Equal(1, (await CheckpointAsync(Rights)).NextOffset);
        Assert.DoesNotContain(Logs.Messages, m => m.Contains("Rebuilding", StringComparison.Ordinal) && !m.Contains("no position is stored", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Handlers_AreToldWhenTheReaderReachesTheEnd()
    {
        containers.SkipWithoutDocker();
        await StartAsync();
        await WaitUntilAsync([], []);

        Assert.Contains(Rights, Log.CaughtUp);
        Assert.Contains(Groups, Log.CaughtUp);
    }

    [Fact]
    public async Task CaughtUp_OnlyAtTheSavedEnd_AndFalseWhileABatchIsSaved()
    {
        containers.SkipWithoutDocker();
        await StartAsync();
        await WaitUntilAsync([], []);
        Assert.Equal(0, RightsProgress.Position);
        var caughtUpInHooks = new ConcurrentQueue<bool>();
        Log.OnCall = (_, _) =>
        {
            caughtUpInHooks.Enqueue(Progress.CaughtUp);
            return Task.CompletedTask;
        };

        // Each transaction ends with a commit marker: the end lies behind it.
        await SendAsync(Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read)), Upsert(UseCase1, Planners, Door, Right(Width, AccessRights.Read)));
        await WaitUntilAsync([$"U1 P {Door} {Width}=Read", $"U1 P {Wall} {FireRating}=Read"]);
        Assert.Equal((3L, 3L), ((await CheckpointAsync(Rights)).NextOffset, RightsProgress.Position));

        await SendAsync(Upsert(UseCase1, Planners, Slab, Right(Width, AccessRights.Read)));
        await WaitUntilAsync([$"U1 P {Door} {Width}=Read", $"U1 P {Slab} {Width}=Read", $"U1 P {Wall} {FireRating}=Read"]);
        Assert.Equal((5L, 5L), ((await CheckpointAsync(Rights)).NextOffset, RightsProgress.Position));

        // The handlers run inside the batch's transaction.
        Assert.NotEmpty(caughtUpInHooks);
        Assert.DoesNotContain(true, caughtUpInHooks);
    }

    [Fact]
    public async Task Position_IsLoadedFromTheCheckpoint_WhenTheTopicIsAssigned()
    {
        containers.SkipWithoutDocker();
        await StartAsync();
        await SendAsync(Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read)));
        await WaitUntilAsync([$"U1 P {Wall} {FireRating}=Read"]);
        await StopAsync();
        var stored = (await CheckpointAsync(Rights)).NextOffset;
        Assert.NotEqual(0, stored);
        await SendAsync(Upsert(UseCase1, Planners, Door, Right(Width, AccessRights.Read)));

        // Blocks the first batch after the restart, before it is saved.
        var blocked = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        Log.OnCall = async (_, _) =>
        {
            blocked.TrySetResult();
            await release.Task;
        };
        try
        {
            await StartAsync();
            await blocked.Task.WaitAsync(Timeout, Ct);

            Assert.Equal(new AccessTopicProgress { Pending = 4 - stored, Position = stored }, RightsProgress);
        }
        finally
        {
            release.TrySetResult();
        }
        await WaitForPositionAsync(4);
    }

    [Fact]
    public async Task ConsumerGroup_GetsTheReadPosition_ForMonitoring()
    {
        containers.SkipWithoutDocker();
        await StartAsync();
        await SendAsync(Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read)), Upsert(UseCase1, Planners, Door, Right(Width, AccessRights.Read)));
        await WaitUntilAsync([$"U1 P {Door} {Width}=Read", $"U1 P {Wall} {FireRating}=Read"]);

        // The end of the topic, past the commit marker at 2.
        using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = BootstrapServers }).Build();
        var partition = new ConsumerGroupTopicPartitions(_group, [new TopicPartition(Rights, 0)]);
        var deadline = DateTime.UtcNow + Timeout;
        long committed;
        while ((committed = (await admin.ListConsumerGroupOffsetsAsync([partition])).Single().Partitions.Single().Offset.Value) != 3)
        {
            if (DateTime.UtcNow > deadline)
                Assert.Fail($"The consumer group is at {committed}, expected 3.");
            await Task.Delay(200, Ct);
        }
        Assert.Equal((await CheckpointAsync(Rights)).NextOffset, RightsProgress.Position);
    }

    [Fact]
    public async Task Pending_ComesFromTheHighWatermark()
    {
        containers.SkipWithoutDocker();
        await StartAsync();
        await SendAsync(Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read)));
        await WaitUntilAsync([$"U1 P {Wall} {FireRating}=Read"]);

        // The reader is stopped while the messages are produced, so that its first fetch already
        // answers with the end of the topic; a reader that fetches while they arrive knows only part of it.
        await StopAsync();

        // Blocks the second batch, after the first was saved.
        var blocked = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        var calls = 0;
        Log.OnCall = async (_, _) =>
        {
            if (Interlocked.Increment(ref calls) == 2)
            {
                blocked.TrySetResult();
                await release.Task;
            }
        };
        // Outside a transaction, so that the high watermark has no commit marker.
        using (var producer = new ProducerBuilder<string, byte[]>(new ProducerConfig { BootstrapServers = BootstrapServers }).Build())
        {
            foreach (var classification in Classifications(3000))
            {
                producer.Produce(Rights, new Message<string, byte[]>
                {
                    Key = AccessEventKeys.ClassificationRights(UseCase1, Planners, classification),
                    Value = AccessEventJson.SerializeToUtf8Bytes(Upsert(UseCase1, Planners, classification, Right(Width, AccessRights.Read))),
                    Headers = new Headers { { AccessEventHeaders.Type, Encoding.UTF8.GetBytes(AccessEventTypes.ClassificationRightsUpserted) } },
                });
            }
            producer.Flush(Ct);
        }
        await StartAsync();
        try
        {
            await blocked.Task.WaitAsync(Timeout, Ct);

            var applied = (await CheckpointAsync(Rights)).NextOffset;
            Assert.InRange(applied, 3, 2 + AccessProjectionConsumer<SampleDbContext>.MaxBatchSize);
            Assert.Equal(new AccessTopicProgress { Pending = 3002 - applied, Position = applied }, RightsProgress);
            Assert.Equal(3002 - applied, Progress.Pending);
        }
        finally
        {
            release.TrySetResult();
        }

        await WaitUntilCaughtUpAsync(3001);
        Assert.Equal(0, Progress.Pending);
    }

    private string BootstrapServers => containers.Kafka!.GetBootstrapAddress();

    private SampleDbContext NewDb() => new(new DbContextOptionsBuilder<SampleDbContext>().UseNpgsql(_connectionString).Options);

    private async Task StartAsync(Action<AccessProjectionOptions>? configure = null) => _host = await StartHostAsync(configure);

    private async Task<IHost> StartHostAsync(Action<AccessProjectionOptions>? configure = null)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Logging.AddProvider(Logs);
        builder.Services.AddSingleton(Log);
        builder.Services.AddDbContext<SampleDbContext>(o => o.UseNpgsql(_connectionString));
        builder.Services.AddAccessProjection<SampleDbContext>(o =>
        {
            o.ConsumerGroup = _group;
            o.BootstrapServers = BootstrapServers;
            configure?.Invoke(o);
        });
        builder.Services.AddAccessProjectionHandler<RecordingHandler>();
        var host = builder.Build();
        _hosts.Add(host);
        await host.StartAsync(Ct);
        return host;
    }

    private async Task StopAsync()
    {
        await _host!.StopAsync(Ct);
        _hosts.Remove(_host);
        _host.Dispose();
        _host = null;
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var db = NewDb();
        await db.Database.ExecuteSqlRawAsync(sql, Ct);
    }

    private async Task WaitForLogAsync(string text)
    {
        var deadline = DateTime.UtcNow + Timeout;
        while (!Logs.Messages.Any(m => m.Contains(text, StringComparison.Ordinal)))
        {
            if (DateTime.UtcNow > deadline)
                Assert.Fail($"No log message contains \"{text}\".");
            await Task.Delay(100, Ct);
        }
    }

    private async Task<List<string>> RightsAsync()
    {
        await using var db = NewDb();
        return Describe(await db.Set<ProjectedClassificationRights>().AsNoTracking().ToListAsync(Ct));
    }

    private async Task<List<string>> GroupsAsync()
    {
        await using var db = NewDb();
        return (await db.Set<ProjectedUserGroup>().AsNoTracking().Select(g => g.Path).ToListAsync(Ct)).Order(StringComparer.Ordinal).ToList();
    }

    private async Task<List<HandledEvent>> HandledAsync()
    {
        await using var db = NewDb();
        return await db.HandledEvents.AsNoTracking().ToListAsync(Ct);
    }

    /// <summary>Waits until the projection is caught up and holds exactly these rights, and these group paths if given.</summary>
    private async Task WaitUntilAsync(string[] rights, string[]? groups = null, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? Timeout);
        while (true)
        {
            var held = await RightsAsync();
            var paths = await GroupsAsync();
            if (Progress.CaughtUp && held.SequenceEqual(rights) && (groups is null || paths.SequenceEqual(groups)))
                return;
            if (DateTime.UtcNow > deadline)
            {
                Assert.Fail($"The projection holds [{string.Join(", ", held.Take(5))}{(held.Count > 5 ? ", ..." : "")}] and groups [{string.Join(", ", paths)}] " +
                    $"({string.Join(", ", Progress.Topics)}), expected [{string.Join(", ", rights.Take(5))}].");
            }
            await Task.Delay(200, Ct);
        }
    }

    private async Task WaitForPositionAsync(long position)
    {
        var deadline = DateTime.UtcNow + Timeout;
        while (RightsProgress.Position != position)
        {
            if (DateTime.UtcNow > deadline)
                Assert.Fail($"The position is {RightsProgress.Position}, expected {position}.");
            await Task.Delay(100, Ct);
        }
    }

    /// <summary>Waits until the projection is caught up and holds <paramref name="count"/> rights rows.</summary>
    private async Task WaitUntilCaughtUpAsync(int count)
    {
        var deadline = DateTime.UtcNow + Timeout;
        while (true)
        {
            await using (var db = NewDb())
            {
                var rows = await db.Set<ProjectedClassificationRights>().CountAsync(Ct);
                if (Progress.CaughtUp && rows == count)
                    return;
                if (DateTime.UtcNow > deadline)
                    Assert.Fail($"The projection holds {rows} rights ({RightsProgress}), expected {count}.");
            }
            await Task.Delay(200, Ct);
        }
    }

    private async Task<AccessCheckpoint> CheckpointAsync(string topic)
    {
        await using var db = NewDb();
        return await db.Set<AccessCheckpoint>().AsNoTracking().SingleAsync(c => c.Topic == topic, Ct);
    }

    private Task SendAsync(params AccessEvent[] events) => SendAsync(abort: false, events);

    /// <summary>Sends the events in one transaction, as the AccessService does; aborts it if asked.</summary>
    private async Task SendAsync(bool abort, params AccessEvent[] events)
    {
        using var producer = new ProducerBuilder<string, byte[]?>(new ProducerConfig
        {
            BootstrapServers = BootstrapServers,
            TransactionalId = "core-access.test",
        }).Build();
        producer.InitTransactions(TimeSpan.FromSeconds(30));
        producer.BeginTransaction();
        await ProduceAsync(producer, DateTimeOffset.UtcNow, events);
        if (abort)
            producer.AbortTransaction();
        else
            producer.CommitTransaction();
    }

    /// <summary>
    /// Sends the events with the timestamp <paramref name="time"/>, outside a transaction: a commit
    /// marker would carry the time it is written.
    /// </summary>
    private async Task SendWrittenAtAsync(DateTimeOffset time, params AccessEvent[] events)
    {
        using var producer = new ProducerBuilder<string, byte[]?>(new ProducerConfig { BootstrapServers = BootstrapServers }).Build();
        await ProduceAsync(producer, time, events);
    }

    private static async Task ProduceAsync(IProducer<string, byte[]?> producer, DateTimeOffset time, AccessEvent[] events)
    {
        var sent = new List<Task>();
        foreach (var accessEvent in events)
        {
            var (key, type, body) = accessEvent switch
            {
                ClassificationRightsUpserted e => (AccessEventKeys.ClassificationRights(e.UseCaseId, e.UserGroupId, e.ClassificationIdentifier),
                    AccessEventTypes.ClassificationRightsUpserted, AccessEventJson.SerializeToUtf8Bytes(e)),
                ClassificationRightsDeleted e => (AccessEventKeys.ClassificationRights(e.UseCaseId, e.UserGroupId, e.ClassificationIdentifier),
                    AccessEventTypes.ClassificationRightsDeleted, null),
                UserGroupUpserted e => (AccessEventKeys.UserGroup(e.UserGroupId), AccessEventTypes.UserGroupUpserted, AccessEventJson.SerializeToUtf8Bytes(e)),
                UserGroupDeleted e => (AccessEventKeys.UserGroup(e.UserGroupId), AccessEventTypes.UserGroupDeleted, (byte[]?)null),
                _ => throw new ArgumentException(accessEvent.GetType().Name),
            };
            var headers = new Headers();
            foreach (var (name, value) in AccessEventHeaders.Create(type, "core-access", time, tombstone: body is null))
                headers.Add(name, Encoding.UTF8.GetBytes(value));
            sent.Add(producer.ProduceAsync(accessEvent.Topic, new Message<string, byte[]?> { Key = key, Value = body, Headers = headers, Timestamp = new Timestamp(time) }, Ct));
        }
        await Task.WhenAll(sent);
    }

    private async Task SendRawAsync(string topic, string key, string eventType, string body)
    {
        using var producer = new ProducerBuilder<string, string>(new ProducerConfig { BootstrapServers = BootstrapServers }).Build();
        await producer.ProduceAsync(topic, new Message<string, string>
        {
            Key = key,
            Value = body,
            Headers = new Headers { { AccessEventHeaders.Type, Encoding.UTF8.GetBytes(eventType) } },
        }, Ct);
    }

    private async Task CreateTopicAsync(string topic)
    {
        using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = BootstrapServers }).Build();
        await admin.CreateTopicsAsync([new TopicSpecification
        {
            Name = topic,
            NumPartitions = 1,
            ReplicationFactor = 1,
            Configs = AccessTopics.Configs.ToDictionary(),
        }]);
        // A new topic takes a moment to show up in the metadata.
        for (var attempt = 0; attempt < 40; attempt++)
        {
            var metadata = admin.GetMetadata(topic, TimeSpan.FromSeconds(5));
            if (metadata.Topics.Single().Error.Code == ErrorCode.NoError && metadata.Topics.Single().Partitions.Count == 1)
                return;
            await Task.Delay(250, Ct);
        }
    }

    private async Task DeleteTopicAsync(string topic)
    {
        using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = BootstrapServers }).Build();
        try
        {
            await admin.DeleteTopicsAsync([topic]);
        }
        catch (DeleteTopicsException ex) when (ex.Results.All(r => r.Error.Code == ErrorCode.UnknownTopicOrPart))
        {
            return;
        }
        for (var attempt = 0; attempt < 40; attempt++)
        {
            if (admin.GetMetadata(TimeSpan.FromSeconds(5)).Topics.All(t => t.Topic != topic))
                return;
            await Task.Delay(250, Ct);
        }
    }
}
