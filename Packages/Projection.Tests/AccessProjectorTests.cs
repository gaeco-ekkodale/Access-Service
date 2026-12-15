// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Projection.Entities;
using Gaeco.Access.Projection.Internal;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Gaeco.Access.Contracts;
using static Gaeco.Access.Projection.Tests.TestEvents;

namespace Gaeco.Access.Projection.Tests;

/// <summary>Batches, rebuilds and the checkpoint as the reader runs them, on PostgreSQL without Kafka.</summary>
public sealed class AccessProjectorTests(Containers containers) : IAsyncLifetime
{
    private const string Rights = AccessTopics.ClassificationRights;
    private const string Groups = AccessTopics.UserGroups;
    private const int BlockSize = AccessProjector<SampleDbContext>.BlockSize;

    private DbProjection _projection = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private HandlerLog Log => _projection.Log;

    public async ValueTask InitializeAsync() => _projection = await DbProjection.CreateAsync(containers);

    public async ValueTask DisposeAsync()
    {
        if (_projection is not null)
            await _projection.DisposeAsync();
    }

    [Theory]
    [InlineData(QueryTrackingBehavior.TrackAll)]
    [InlineData(QueryTrackingBehavior.NoTracking)]
    public async Task Batch_UpsertsAndTombstones_AreSavedWithThePosition_TheLastMessagePerKeyCounts(QueryTrackingBehavior tracking)
    {
        await _projection.DisposeAsync();
        _projection = await DbProjection.CreateAsync(containers, tracking);
        await ReadingAsync();

        await ApplyBatchAsync(Rights, 3, Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read)),
            Upsert(UseCase1, Planners, Door, Right(Width, AccessRights.Read)), Upsert(UseCase1, Facility, Wall, Right(FireRating, AccessRights.Write)));
        await ApplyBatchAsync(Rights, 9, Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Write)), Delete(UseCase1, Planners, Door),
            Upsert(UseCase1, Facility, Wall, Right(FireRating, AccessRights.Write)), Delete(UseCase1, Planners, Door), Upsert(UseCase1, Planners, Door, Right(Width, AccessRights.Write)));

        Assert.Equal((9L, false), await CheckpointAsync(Rights));
        Assert.Equal(
            [$"U1 F {Wall} {FireRating}=Write", $"U1 P {Door} {Width}=Write", $"U1 P {Wall} {FireRating}=Write"],
            await RightsAsync());
        Assert.Equal(
            [(Wall, true), (Door, true), (Wall, true), (Wall, false), (Door, false)],
            Log.Of<ClassificationRightsUpsertedChange>().Select(c => (c.ClassificationIdentifier, c.IsNew)));
        Assert.Empty(Log.Of<ClassificationRightsDeletedChange>());
        Assert.Equal(5, (await _projection.RowsAsync<HandledEvent>()).Count);
    }

    [Fact]
    public async Task HookLists_AreInMessageOrder_OneCallPerTopicAndBatch_NoCallWithoutChanges()
    {
        await ReadingAsync();
        await ApplyBatchAsync(Rights, 2, Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read)), Upsert(UseCase1, Planners, Door, Right(Width, AccessRights.Read)));
        Log.Clear();

        // One polled batch over both topics.
        await _projection.ProjectorAsync(async p => await p.ApplyAsync(
        [
            await BatchAsync(p, Rights, 7, Upsert(UseCase1, Planners, Door, Right(Width, AccessRights.Read)), Delete(UseCase1, Planners, Wall),
                Upsert(UseCase1, Planners, Roof, Right(Width, AccessRights.Read)), Upsert(UseCase1, Planners, Slab, Right(Width, AccessRights.Read)),
                Upsert(UseCase1, Planners, Door, Right(Width, AccessRights.Write))),
            await BatchAsync(p, Groups, 2, Group(Planners, "/Planners"), Group(Facility, "/Facility")),
        ], Ct));

        Assert.Equal(2, Log.Batches.Count);
        var rights = Log.Batches[0];
        Assert.Equal([(Roof, true), (Slab, true), (Door, false)], rights.UpsertedClassificationRights.Select(c => (c.ClassificationIdentifier, c.IsNew)));
        Assert.Equal([Wall], rights.DeletedClassificationRights.Select(c => c.ClassificationIdentifier));
        Assert.Equal([new PropertyAccessRight(Width, AccessRights.Write)], rights.UpsertedClassificationRights[^1].Properties);
        Assert.Empty(rights.UpsertedUserGroups);
        var groups = Log.Batches[1];
        Assert.Equal([("/Planners", true), ("/Facility", true)], groups.UpsertedUserGroups.Select(c => (c.Path, c.IsNew)));
        Assert.Empty(groups.UpsertedClassificationRights);

        // Nothing changed: no call, but the position moves.
        await ApplyBatchAsync(Rights, 8, Upsert(UseCase1, Planners, Door, Right(Width, AccessRights.Write)), Delete(UseCase2, Planners, Wall));
        Assert.Equal(2, Log.Batches.Count);
        Assert.Equal((8L, false), await CheckpointAsync(Rights));
    }

    [Fact]
    public async Task Batch_OverBothTopics_IsOneTransaction_AHandlerFailureRollsBackBothAndTheirPositions()
    {
        await ReadingAsync();
        Log.FailWhen = c => c is UserGroupUpsertedChange;

        await Assert.ThrowsAsync<InvalidOperationException>(() => _projection.ProjectorAsync(async p => await p.ApplyAsync(
        [
            await BatchAsync(p, Rights, 1, Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read))),
            await BatchAsync(p, Groups, 1, Group(Planners, "/Planners")),
        ], Ct)));

        Assert.Empty(await RightsAsync());
        Assert.Empty(await _projection.RowsAsync<ProjectedUserGroup>());
        Assert.Empty(await _projection.RowsAsync<HandledEvent>());
        Assert.Equal((0L, false), await CheckpointAsync(Rights));
        Assert.Equal((0L, false), await CheckpointAsync(Groups));
    }

    [Fact]
    public async Task Batch_HookThrowsATransientException_ReachesTheCallerWrapped()
    {
        await ReadingAsync();
        Log.OnCall = (_, _) => throw new TimeoutException("Simulated timeout.");

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ApplyBatchAsync(Rights, 1, Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read))));

        Assert.IsType<TimeoutException>(ex.GetBaseException());
        Assert.Empty(await RightsAsync());
        Assert.Empty(await _projection.RowsAsync<HandledEvent>());
        Assert.Equal((0L, false), await CheckpointAsync(Rights));
    }

    [Fact]
    public async Task Batch_HookThrowsATransientException_WithRetryOnFailure_TheWholeBatchIsRetried()
    {
        await _projection.DisposeAsync();
        _projection = await DbProjection.CreateAsync(containers, retryOnFailure: true);
        await ReadingAsync();
        var calls = 0;
        Log.OnCall = (_, _) => ++calls == 1 ? throw new TimeoutException("Simulated timeout.") : Task.CompletedTask;

        await ApplyBatchAsync(Rights, 1, Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read)));

        Assert.Equal(2, calls);
        Assert.Equal([$"U1 P {Wall} {FireRating}=Read"], await RightsAsync());
        Assert.Equal([Wall], (await _projection.RowsAsync<HandledEvent>()).Select(h => h.Key));
        Assert.Equal((1L, false), await CheckpointAsync(Rights));
    }

    [Fact]
    public async Task Batch_HandlerQueriesTheProjectionAsTheBatchLeavesIt_AndItsChangesCommitWithIt()
    {
        await ReadingAsync();
        await ApplyBatchAsync(Rights, 1, Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read)));
        List<string> seen = [];
        Log.OnCall = async (db, _) => seen = await db.Set<ProjectedClassificationRights>().Select(r => r.ClassificationIdentifier).ToListAsync(Ct);

        await ApplyBatchAsync(Rights, 3, Delete(UseCase1, Planners, Wall), Upsert(UseCase1, Planners, Door, Right(Width, AccessRights.Read)));

        Assert.Equal([Door], seen);
        Assert.Equal(["RightsUpserted", "RightsUpserted", "RightsDeleted"], (await _projection.RowsAsync<HandledEvent>()).OrderBy(h => h.Id).Select(h => h.Hook));
    }

    [Fact]
    public async Task Batch_WithoutCheckpoint_FailsAndWritesNothing()
    {
        await Assert.ThrowsAsync<CheckpointConflictException>(() =>
            _projection.ProjectorAsync(p => p.ApplyAsync([Batch(Rights, 0, 1, 0, false, Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read)))], Ct)));

        Assert.Empty(await RightsAsync());
    }

    [Fact]
    public async Task TwoReaders_OnOneDatabase_SecondFailsCleanly_NoDoubleHooks()
    {
        await ReadingAsync();
        var seen = await _projection.ProjectorAsync(p => p.ReadCheckpointAsync(Rights, Ct));
        var wall = Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read));

        // Both readers read the checkpoint at 0 and the same messages.
        await _projection.ProjectorAsync(p => p.ApplyAsync([Batch(Rights, 0, 2, seen!.Generation, false, wall)], Ct));
        await Assert.ThrowsAsync<CheckpointConflictException>(() =>
            _projection.ProjectorAsync(p => p.ApplyAsync([Batch(Rights, 0, 2, seen!.Generation, false, wall, Upsert(UseCase1, Planners, Door, Right(Width, AccessRights.Read)))], Ct)));
        await Assert.ThrowsAsync<CheckpointConflictException>(() =>
            _projection.ProjectorAsync(p => p.SavePositionAsync(Rights, 0, seen!.Generation, 3, Ct)));
        await Assert.ThrowsAsync<CheckpointConflictException>(() =>
            _projection.ProjectorAsync(p => p.StartRebuildAsync(Rights, "b", 0, seen, Ct)));
        await Assert.ThrowsAsync<CheckpointConflictException>(() =>
            _projection.ProjectorAsync(p => p.StartRebuildAsync(Rights, "b", 0, null, Ct)));
        await Assert.ThrowsAsync<CheckpointConflictException>(() =>
            _projection.ProjectorAsync(p => p.FinishRebuildAsync(Rights, 0, seen!.Generation, 3, Ct)));

        Assert.Equal([$"U1 P {Wall} {FireRating}=Read"], await RightsAsync());
        Assert.Equal([Wall], (await _projection.RowsAsync<HandledEvent>()).Select(h => h.Key));
        Assert.Equal((2L, false), await CheckpointAsync(Rights));
    }

    [Fact]
    public async Task TwoReaders_OneEndsTheRebuildOfAnEmptyTopic_TheOtherStillRebuildingFails()
    {
        await StartRebuildAsync(Rights, "a");
        var seen = (await _projection.ProjectorAsync(p => p.ReadCheckpointAsync(Rights, Ct)))!;

        // The first reader ends the rebuild at the same position; the second still takes it for a rebuild.
        await FinishRebuildAsync(Rights, 0);
        await Assert.ThrowsAsync<CheckpointConflictException>(() =>
            _projection.ProjectorAsync(p => p.ApplyAsync([Batch(Rights, 0, 1, seen.Generation, rebuilding: true, Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read)))], Ct)));
        await Assert.ThrowsAsync<CheckpointConflictException>(() =>
            _projection.ProjectorAsync(p => p.StartRebuildAsync(Rights, "b", 0, seen, Ct)));

        // Its batch would have kept the state before it and raised no hook.
        await ApplyBatchAsync(Rights, 1, Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read)));
        Assert.Equal([(Wall, true)], Log.Of<ClassificationRightsUpsertedChange>().Select(c => (c.ClassificationIdentifier, c.IsNew)));
    }

    [Fact]
    public async Task UnchangedRights_GetOnlyTheNewGeneration_WithoutHook_AndTheSameGenerationWritesNothing()
    {
        await ReadingAsync();
        await ApplyBatchAsync(Rights, 1, Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Write), Right(IsExternal, AccessRights.Read)));
        var (written, _) = await StampAsync();
        Log.Clear();

        var second = await StartRebuildAsync(Rights, "b");
        // The same rights in another order.
        await ApplyBatchAsync(Rights, 1, Upsert(UseCase1, Planners, Wall, Right(IsExternal, AccessRights.Read), Right(FireRating, AccessRights.Write)));
        await FinishRebuildAsync(Rights, 2);

        Assert.Empty(Log.Batches);
        Assert.Equal([second], await GenerationsAsync());
        var (updatedAt, version) = await StampAsync();
        Assert.Equal(written, updatedAt);

        // The same content and generation again: the row is not written at all.
        await ApplyBatchAsync(Rights, 3, Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Write), Right(IsExternal, AccessRights.Read)));
        Assert.Equal(version, (await StampAsync()).Version);
    }

    [Fact]
    public async Task Upsert_WithTheSameProjectedContent_IsNoChange_WhateverTheBodyHoldsBeyondIt()
    {
        await _projection.ApplyAsync(Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Write)), Group(Planners, "/Planners"));
        Log.Clear();

        // A repeated property keeps its strongest right and an unknown right is left out: the same projected rights.
        await _projection.ApplyAsync(
            Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read), Right(FireRating, AccessRights.Write), Right(IsExternal, "Admin")),
            Group(Planners, "/Planners"));
        Assert.Empty(Log.Batches);

        await _projection.ApplyAsync(Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read)));
        Assert.Equal([AccessRights.Read], Assert.Single(Log.Of<ClassificationRightsUpsertedChange>()).Properties.Select(p => p.Right));
    }

    [Fact]
    public async Task Rebuild_OverUncompactedHistory_EmitsOnlyNetChanges()
    {
        await ReadingAsync();
        await ApplyBatchAsync(Rights, 4, Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read)), Upsert(UseCase1, Planners, Door, Right(Width, AccessRights.Read)),
            Upsert(UseCase1, Planners, Slab, Right(Width, AccessRights.Read)), Upsert(UseCase1, Planners, Roof, Right(Width, AccessRights.Read)));
        Log.Clear();

        // The topic again from its start, with every intermediate state of the last hour.
        await StartRebuildAsync(Rights, "b");
        await ApplyBatchAsync(Rights, 4, Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Write)), Upsert(UseCase1, Planners, Door, Right(Width, AccessRights.Read)),
            Delete(UseCase1, Planners, Slab), Upsert(UseCase1, Planners, Beam, Right(Width, AccessRights.Read)));
        await ApplyBatchAsync(Rights, 10, Delete(UseCase1, Planners, Wall), Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read)),
            Delete(UseCase1, Planners, Beam), Upsert(UseCase1, Planners, Slab, Right(Width, AccessRights.Read)),
            Upsert(UseCase1, Planners, Door, Right(Width, AccessRights.Write)), Upsert(UseCase2, Planners, Wall, Right(FireRating, AccessRights.Read)));
        Assert.Empty(Log.Batches);

        await FinishRebuildAsync(Rights, 11);

        // Wall: changed and changed back; Slab: deleted and recreated; Beam: created and deleted; Roof: not on the topic.
        var call = Assert.Single(Log.Batches);
        Assert.Equal([(UseCase1, Door, false), (UseCase2, Wall, true)], call.UpsertedClassificationRights.Select(c => (c.UseCaseId, c.ClassificationIdentifier, c.IsNew)));
        Assert.Equal([Width], call.UpsertedClassificationRights[0].Properties.Select(p => p.PropertyIdentifier));
        Assert.Equal([Roof], call.DeletedClassificationRights.Select(c => c.ClassificationIdentifier));
        Assert.Equal(
            [$"U1 P {Door} {Width}=Write", $"U1 P {Slab} {Width}=Read", $"U1 P {Wall} {FireRating}=Read", $"U2 P {Wall} {FireRating}=Read"],
            await RightsAsync());
        Assert.Equal((11L, false), await CheckpointAsync(Rights));
        Assert.Empty(await _projection.RowsAsync<ClassificationRightsRebuildEntry>());
    }

    [Fact]
    public async Task Rebuild_OfUserGroups_OverUncompactedHistory_EmitsOnlyNetChanges_AndLeavesTheRightsAlone()
    {
        await ReadingAsync();
        await ApplyBatchAsync(Rights, 1, Upsert(UseCase1, Facility, Wall, Right(FireRating, AccessRights.Read)));
        await ApplyBatchAsync(Groups, 3, Group(Planners, "/Planners"), Group(Facility, "/Facility"), Group(Lighting, "/Lighting"));
        Log.Clear();

        await StartRebuildAsync(Groups, "b");
        await ApplyBatchAsync(Groups, 5, Group(Planners, "/Planners/Old"), GroupDeleted(Planners), Group(Planners, "/Planners"),
            Group(Facility, "/Facility"), Group(Facility, "/Facility/Moved"));
        await FinishRebuildAsync(Groups, 6);

        var call = Assert.Single(Log.Batches);
        Assert.Equal([("/Facility/Moved", false)], call.UpsertedUserGroups.Select(c => (c.Path, c.IsNew)));
        Assert.Equal([Lighting], call.DeletedUserGroups.Select(c => c.UserGroupId));
        Assert.Empty(call.DeletedClassificationRights);
        Assert.Equal([$"U1 F {Wall} {FireRating}=Read"], await RightsAsync());
        Assert.Equal((6L, false), await CheckpointAsync(Groups));
        Assert.Equal((1L, false), await CheckpointAsync(Rights));
    }

    [Fact]
    public async Task CrashMidRebuild_ThenResume_EmitsTheCorrectNetChanges()
    {
        await ReadingAsync();
        await ApplyBatchAsync(Rights, 3, Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read)), Upsert(UseCase1, Planners, Door, Right(Width, AccessRights.Read)),
            Upsert(UseCase1, Planners, Slab, Right(Width, AccessRights.Read)));
        Log.Clear();
        await StartRebuildAsync(Rights, "b");
        await ApplyBatchAsync(Rights, 3, Delete(UseCase1, Planners, Wall), Upsert(UseCase1, Planners, Door, Right(Width, AccessRights.Write)),
            Upsert(UseCase1, Planners, Beam, Right(Width, AccessRights.Read)));

        // The process stops here; the reader resumes the rebuild at its saved position, in its generation.
        Assert.Equal((3L, true), await CheckpointAsync(Rights));
        await ApplyBatchAsync(Rights, 6, Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read)), Upsert(UseCase1, Planners, Door, Right(Width, AccessRights.Read)),
            Delete(UseCase1, Planners, Beam));
        await FinishRebuildAsync(Rights, 7);

        var call = Assert.Single(Log.Batches);
        Assert.Empty(call.UpsertedClassificationRights);
        Assert.Equal([Slab], call.DeletedClassificationRights.Select(c => c.ClassificationIdentifier));
    }

    [Fact]
    public async Task CrashMidRebuild_ThenANewRebuild_EmitsTheNetChangesAgainstTheStateBeforeTheFirst()
    {
        await ReadingAsync();
        await ApplyBatchAsync(Rights, 3, Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read)), Upsert(UseCase1, Planners, Door, Right(Width, AccessRights.Read)),
            Upsert(UseCase1, Planners, Slab, Right(Width, AccessRights.Read)));
        Log.Clear();
        var first = await StartRebuildAsync(Rights, "b");
        await ApplyBatchAsync(Rights, 3, Delete(UseCase1, Planners, Wall), Upsert(UseCase1, Planners, Door, Right(Width, AccessRights.Write)),
            Upsert(UseCase1, Planners, Beam, Right(Width, AccessRights.Write)));

        // The topic was recreated meanwhile: another rebuild, over the remains of the first.
        var second = await StartRebuildAsync(Rights, "c");
        Assert.True(second > first);
        await ApplyBatchAsync(Rights, 3, Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read)), Upsert(UseCase1, Planners, Door, Right(IsExternal, AccessRights.Read)),
            Upsert(UseCase1, Planners, Beam, Right(Width, AccessRights.Read)));
        await FinishRebuildAsync(Rights, 4);

        var call = Assert.Single(Log.Batches);
        Assert.Equal([(Beam, true), (Door, false)], call.UpsertedClassificationRights.Select(c => (c.ClassificationIdentifier, c.IsNew)));
        Assert.Equal([Slab], call.DeletedClassificationRights.Select(c => c.ClassificationIdentifier));
        Assert.Equal([$"U1 P {Beam} {Width}=Read", $"U1 P {Door} {IsExternal}=Read", $"U1 P {Wall} {FireRating}=Read"], await RightsAsync());
    }

    [Fact]
    public async Task FinishRebuild_InBlocks_AHandlerFailingInALaterBlock_ResumesWithoutLosingOrRepeatingChanges()
    {
        // Keys that differ only in the classification, so the keyset pages within one use case and group.
        var gone = Classifications(BlockSize + 2);
        await ReadingAsync();
        await ApplyBatchAsync(Rights, 5, [Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read)),
            .. gone.Select(c => Upsert(UseCase2, Facility, c, Right(Width, AccessRights.Read)))]);
        Log.Clear();
        await StartRebuildAsync(Rights, "b");
        await ApplyBatchAsync(Rights, 1, Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Write)));
        Log.FailWhen = c => c is ClassificationRightsDeletedChange { ClassificationIdentifier: var id } && id == gone[^1];

        await Assert.ThrowsAsync<InvalidOperationException>(() => FinishRebuildAsync(Rights, 2));

        // The first block is reported and committed; the rest, and the end of the rebuild, are not.
        Assert.Equal([BlockSize], Log.Batches.Select(b => b.UpsertedClassificationRights.Count + b.DeletedClassificationRights.Count));
        Assert.Equal((1L, true), await CheckpointAsync(Rights));

        Log.FailWhen = null;
        await FinishRebuildAsync(Rights, 2);

        Assert.Equal([Wall], Log.Of<ClassificationRightsUpsertedChange>().Select(c => c.ClassificationIdentifier));
        Assert.Equal(gone, Log.Of<ClassificationRightsDeletedChange>().Select(c => c.ClassificationIdentifier).Order(StringComparer.Ordinal));
        Assert.Equal(2, Log.Batches.Count);
        Assert.Equal([$"U1 P {Wall} {FireRating}=Write"], await RightsAsync());
        Assert.Equal((2L, false), await CheckpointAsync(Rights));
    }

    [Fact]
    public async Task FinishRebuild_OfUserGroups_InBlocks()
    {
        var gone = GroupIds(BlockSize + 2);
        await ReadingAsync();
        await ApplyBatchAsync(Groups, 2, [Group(Planners, "/Planners"), .. gone.Select(id => Group(id, "/G" + id))]);
        Log.Clear();
        await StartRebuildAsync(Groups, "b");
        await ApplyBatchAsync(Groups, 1, Group(Planners, "/Planners"));

        await FinishRebuildAsync(Groups, 2);

        // Unchanged Planners is the first key of the first block.
        Assert.Equal([BlockSize - 1, 3], Log.Batches.Select(b => b.DeletedUserGroups.Count));
        Assert.Equal(gone, Log.Of<UserGroupDeletedChange>().Select(c => c.UserGroupId));
        Assert.Equal([Planners], (await _projection.RowsAsync<ProjectedUserGroup>()).Select(g => g.UserGroupId));
    }

    [Fact]
    public async Task Rebuild_ThatWritesNothing_DeletesEverything_WhenFinished()
    {
        await ReadingAsync();
        await ApplyBatchAsync(Rights, 2, Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read)), Upsert(UseCase1, Planners, Door, Right(Width, AccessRights.Read)));
        Log.Clear();
        await StartRebuildAsync(Rights, "b");

        await FinishRebuildAsync(Rights, 4);

        Assert.Equal([Door, Wall], Log.Of<ClassificationRightsDeletedChange>().Select(c => c.ClassificationIdentifier));
        Assert.Empty(await RightsAsync());
        Assert.Equal((4L, false), await CheckpointAsync(Rights));
    }

    [Fact]
    public async Task StartRebuild_TakesAGenerationAboveTheCheckpointAndEveryRowOfItsTopic()
    {
        Assert.Equal(1, await StartRebuildAsync(Rights, "a"));
        Assert.Equal(1, await StartRebuildAsync(Groups, "a"));
        await _projection.DbAsync(db => db.Database.ExecuteSqlRawAsync($"UPDATE access_checkpoint SET generation = 7 WHERE topic = '{Rights}'", Ct));
        await ApplyBatchAsync(Rights, 1, Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read)));

        Assert.Equal(8, await StartRebuildAsync(Rights, "a"));
        Assert.Equal(9, await StartRebuildAsync(Rights, "a"));
        Assert.Equal(2, await StartRebuildAsync(Groups, "a"));
        // A checkpoint deleted by hand: still above the rows.
        await _projection.DbAsync(db => db.Database.ExecuteSqlRawAsync("DELETE FROM access_checkpoint", Ct));
        Assert.Equal(8, await StartRebuildAsync(Rights, "a"));
        Assert.Equal(1, await StartRebuildAsync(Groups, "a"));
    }

    [Fact]
    public async Task ReaderRules_UnknownAndMissingRightsAreLeftOut_ARepeatedPropertyKeepsTheStrongest()
    {
        await _projection.ApplyAsync(Upsert(UseCase1, Planners, Wall,
            Right(FireRating, AccessRights.Read), Right(FireRating, AccessRights.Write), Right(IsExternal, "Admin"), Right("", AccessRights.Read), null!));

        Assert.Equal([$"U1 P {Wall} {FireRating}=Write"], await RightsAsync());
        Assert.Equal([new PropertyAccessRight(FireRating, AccessRights.Write)], Assert.Single(Log.Of<ClassificationRightsUpsertedChange>()).Properties);
    }

    [Fact]
    public async Task ReaderRules_AnUpsertWithNoKnownRight_RemovesTheKeyLikeATombstone()
    {
        await _projection.ApplyAsync(
            Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Write)),
            Upsert(UseCase1, Planners, Wall, Right(FireRating, "Admin")),
            Upsert(UseCase1, Planners, Door));

        Assert.Empty(await RightsAsync());
        Assert.Equal([Wall], Log.Of<ClassificationRightsDeletedChange>().Select(c => c.ClassificationIdentifier));
    }

    [Fact]
    public async Task ReaderRules_AUserGroupWithoutName_TakesThePath()
    {
        await _projection.ApplyAsync(new UserGroupUpserted { UserGroupId = Planners, Path = "/Planners" });

        var group = Assert.Single(await _projection.RowsAsync<ProjectedUserGroup>());
        Assert.Equal(("/Planners", "/Planners"), (group.Name, group.Path));
    }

    [Fact]
    public async Task Rights_ManyPropertiesAndUnusualIdentifiers_OneRowPerKey_PropertiesInOrdinalOrder()
    {
        var properties = Enumerable.Range(0, 300).Select(i => Right($"Pset_{299 - i:D3}.Prop", AccessRights.Read))
            .Append(Right("Tür.Breite", AccessRights.Write)).Append(Right("a\"b\\c", AccessRights.Read)).ToArray();
        const string classification = "https://ifc/IfcWall#a b/Tür";

        await _projection.ApplyAsync(Upsert(UseCase1, Planners, classification, properties));

        var row = Assert.Single(await _projection.RowsAsync<ProjectedClassificationRights>());
        Assert.Equal(classification, row.ClassificationIdentifier);
        Assert.Equal(properties.Select(p => p.PropertyIdentifier).Order(StringComparer.Ordinal), row.Properties.Select(p => p.PropertyIdentifier));
        Assert.Equal(AccessRights.Write, row.Properties.Single(p => p.PropertyIdentifier == "Tür.Breite").Right);
    }

    [Fact]
    public async Task TestApi_Upserted_StoresTheRowsAndRaisesTheHook()
    {
        await _projection.ApplyAsync(Upsert(UseCase1, Planners, Wall, Right(IsExternal, AccessRights.Read), Right(FireRating, AccessRights.Write)), Group(Planners, "/Planners"));

        var row = Assert.Single(await _projection.RowsAsync<ProjectedClassificationRights>());
        Assert.Equal((UseCase1, Planners, Wall), (row.UseCaseId, row.UserGroupId, row.ClassificationIdentifier));
        Assert.Equal([new PropertyAccessRight(FireRating, AccessRights.Write), new PropertyAccessRight(IsExternal, AccessRights.Read)], row.Properties);
        Assert.True(Assert.Single(Log.Of<ClassificationRightsUpsertedChange>()).IsNew);
        var group = Assert.Single(Log.Of<UserGroupUpsertedChange>());
        Assert.Equal(("Planners", "/Planners", true), (group.Name, group.Path, group.IsNew));
    }

    [Fact]
    public async Task TestApi_UpsertedAgain_ReplacesOnlyChangedContent_AndRaisesTheHookOnlyThen()
    {
        await _projection.ApplyAsync(Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read)), Upsert(UseCase1, Facility, Wall, Right(FireRating, AccessRights.Read)),
            Group(Planners, "/Planners"));

        await _projection.ApplyAsync(Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Write)), Upsert(UseCase1, Facility, Wall, Right(FireRating, AccessRights.Read)),
            Group(Planners, "/Planners"), Group(Planners, "/Planners/Renamed"));

        Assert.Equal([$"U1 F {Wall} {FireRating}=Read", $"U1 P {Wall} {FireRating}=Write"], await RightsAsync());
        Assert.Equal([(Planners, true), (Facility, true), (Planners, false)], Log.Of<ClassificationRightsUpsertedChange>().Select(c => (c.UserGroupId, c.IsNew)));
        Assert.Equal([("/Planners", true), ("/Planners/Renamed", false)], Log.Of<UserGroupUpsertedChange>().Select(c => (c.Path, c.IsNew)));
    }

    [Fact]
    public async Task TestApi_Deleted_RemovesTheRow_AndRaisesTheHookOnlyWhenHeld()
    {
        await _projection.ApplyAsync(Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read)), Upsert(UseCase2, Planners, Wall, Right(FireRating, AccessRights.Read)),
            Group(Planners, "/Planners"));

        await _projection.ApplyAsync(Delete(UseCase1, Planners, Wall), Delete(UseCase1, Facility, Wall), GroupDeleted(Planners), GroupDeleted(Facility));

        Assert.Equal([$"U2 P {Wall} {FireRating}=Read"], await RightsAsync());
        Assert.Empty(await _projection.RowsAsync<ProjectedUserGroup>());
        Assert.Equal(UseCase1, Assert.Single(Log.Of<ClassificationRightsDeletedChange>()).UseCaseId);
        Assert.Equal(Planners, Assert.Single(Log.Of<UserGroupDeletedChange>()).UserGroupId);
    }

    [Fact]
    public async Task TestApi_HandlerFails_RollsBackTheProjectionAndTheHandlersWrites()
    {
        Log.FailuresLeft = 1;

        await Assert.ThrowsAsync<InvalidOperationException>(() => _projection.ApplyAsync(Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read))));

        Assert.Empty(await RightsAsync());
        Assert.Empty(await _projection.RowsAsync<HandledEvent>());
    }

    [Fact]
    public async Task TestApi_InTheCallersTransaction_KeepsItOpen()
    {
        await using var scope = _projection.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SampleDbContext>();
        var projector = scope.ServiceProvider.GetRequiredService<Testing.IAccessProjector>();
        await using var transaction = await db.Database.BeginTransactionAsync(Ct);

        await projector.ApplyAsync(Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read)), Ct);
        await projector.ApplyAsync(Delete(UseCase1, Planners, Wall), Ct);
        await projector.ApplyAsync(Group(Planners, "/Planners"), Ct);

        Assert.Same(transaction, db.Database.CurrentTransaction);
        await transaction.RollbackAsync(Ct);
        Assert.Empty(await _projection.RowsAsync<ProjectedClassificationRights>());
        Assert.Empty(await _projection.RowsAsync<ProjectedUserGroup>());
    }

    [Fact]
    public async Task TestApi_DuringARebuild_WritesItsGeneration_SoTheSweepKeepsIt()
    {
        var generation = await StartRebuildAsync(Rights, "a");

        await _projection.ApplyAsync(Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Read)));
        Assert.Empty(Log.Batches);
        await FinishRebuildAsync(Rights, 1);

        Assert.Equal([generation], await GenerationsAsync());
        Assert.Equal([(Wall, true)], Log.Of<ClassificationRightsUpsertedChange>().Select(c => (c.ClassificationIdentifier, c.IsNew)));
    }

    public static TheoryData<AccessEvent> EventsTheReaderWouldSkip() =>
    [
        Upsert(Guid.Empty, Planners, Wall, Right(FireRating, AccessRights.Read)),
        Upsert(UseCase1, Guid.Empty, Wall, Right(FireRating, AccessRights.Read)),
        Upsert(UseCase1, Planners, "", Right(FireRating, AccessRights.Read)),
        Delete(UseCase1, Planners, ""),
        new UserGroupUpserted { UserGroupId = Planners, Name = "Planners" },
        Group(Guid.Empty, "/Planners"),
        GroupDeleted(Guid.Empty),
    ];

    [Theory]
    [MemberData(nameof(EventsTheReaderWouldSkip))]
    public async Task TestApi_EventTheReaderWouldSkip_ThrowsFormatException(AccessEvent accessEvent)
    {
        await Assert.ThrowsAsync<FormatException>(() => _projection.ApplyAsync(accessEvent));
    }

    /// <summary>Checkpoints at 0 that are not rebuilding, as after a rebuild of empty topics.</summary>
    private async Task ReadingAsync()
    {
        foreach (var topic in new[] { Rights, Groups })
        {
            await StartRebuildAsync(topic, "a");
            await FinishRebuildAsync(topic, 0);
        }
        Log.Clear();
    }

    private Task<long> StartRebuildAsync(string topic, string topicId) => _projection.ProjectorAsync(async p =>
        await p.StartRebuildAsync(topic, topicId, 0, await p.ReadCheckpointAsync(topic, Ct), Ct));

    /// <summary>Applies a batch of one topic from the stored position to <paramref name="next"/>, as the reader does.</summary>
    private Task ApplyBatchAsync(string topic, long next, params AccessEvent[] events) => _projection.ProjectorAsync(async p =>
        await p.ApplyAsync([await BatchAsync(p, topic, next, events)], Ct));

    private static async Task<TopicBatch> BatchAsync(AccessProjector<SampleDbContext> projector, string topic, long next, params AccessEvent[] events)
    {
        var checkpoint = (await projector.ReadCheckpointAsync(topic, Ct))!;
        return Batch(topic, checkpoint.NextOffset, next, checkpoint.Generation, checkpoint.Rebuilding, events);
    }

    private Task FinishRebuildAsync(string topic, long next) => _projection.ProjectorAsync(async p =>
    {
        var checkpoint = (await p.ReadCheckpointAsync(topic, Ct))!;
        await p.FinishRebuildAsync(topic, checkpoint.NextOffset, checkpoint.Generation, next, Ct);
    });

    private static TopicBatch Batch(string topic, long from, long next, long generation, bool rebuilding, params AccessEvent[] events) =>
        new(topic, from, next, generation, rebuilding, events.Select(Message).ToList());

    private async Task<(long Next, bool Rebuilding)> CheckpointAsync(string topic)
    {
        var checkpoint = Assert.Single(await _projection.RowsAsync<AccessCheckpoint>(), c => c.Topic == topic);
        return (checkpoint.NextOffset, checkpoint.Rebuilding);
    }

    /// <summary>When the only rights row last changed its content, and its row version.</summary>
    private async Task<(DateTimeOffset UpdatedAt, long Version)> StampAsync()
    {
        var updatedAt = Assert.Single(await _projection.RowsAsync<ProjectedClassificationRights>()).UpdatedAt;
        var version = await _projection.DbAsync(db => db.Database
            .SqlQueryRaw<long>("SELECT xmin::text::bigint AS \"Value\" FROM access_classification_rights").SingleAsync(Ct));
        return (updatedAt, version);
    }

    private Task<List<long>> GenerationsAsync() => _projection.DbAsync(db =>
        db.Set<ProjectedClassificationRights>().Select(r => EF.Property<long>(r, "Generation")).ToListAsync(Ct));

    private async Task<List<string>> RightsAsync() => Describe(await _projection.RowsAsync<ProjectedClassificationRights>());
}
