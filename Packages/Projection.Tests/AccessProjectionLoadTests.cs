// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Diagnostics;
using Gaeco.Access.Projection.Internal;
using Microsoft.EntityFrameworkCore;
using Xunit;
using Gaeco.Access.Contracts;
using static Gaeco.Access.Projection.Tests.TestEvents;

namespace Gaeco.Access.Projection.Tests;

/// <summary>
/// The rights of one user group on an IFC guideline (1418 classifications with 170 properties each)
/// added, applied again unchanged, rebuilt, and removed in reader batches against PostgreSQL. Logs the
/// times.
/// </summary>
public sealed class AccessProjectionLoadTests(Containers containers, ITestOutputHelper output) : IAsyncLifetime
{
    private const int ClassificationCount = 1418;
    private const int PropertiesPerClassification = 170;
    private const int BatchSize = AccessProjectionConsumer<SampleDbContext>.MaxBatchSize;
    private const string Topic = AccessTopics.ClassificationRights;

    private DbProjection _projection = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _projection = await DbProjection.CreateAsync(containers);

    public async ValueTask DisposeAsync()
    {
        if (_projection is not null)
            await _projection.DisposeAsync();
    }

    [Fact]
    public async Task AddAgainRebuildAndRemoveTheRightsOfOneGroup()
    {
        var properties = Enumerable.Range(0, PropertiesPerClassification)
            .Select(p => Right($"Pset_LoadCommon.Property{p:D3}", p % 3 == 0 ? AccessRights.Write : AccessRights.Read))
            .ToArray();
        var classifications = Classifications(ClassificationCount);
        var upserts = classifications.Select(c => Message(Upsert(UseCase1, Planners, c, properties))).ToList();
        var tombstones = classifications.Select(c => Message(Delete(UseCase1, Planners, c))).ToList();
        await StartRebuildAsync("a");
        await _projection.ProjectorAsync(p => p.FinishRebuildAsync(Topic, 0, 1, 0, Ct));

        var add = await ApplyAsync(upserts);
        Assert.Equal(ClassificationCount, _projection.Log.Of<ClassificationRightsUpsertedChange>().Count);
        // The same rights again: nothing changes.
        var again = await ApplyAsync(upserts);
        Assert.Equal(ClassificationCount, _projection.Log.Of<ClassificationRightsUpsertedChange>().Count);

        await StartRebuildAsync("b");
        var rebuild = await ApplyAsync(upserts);
        var watch = Stopwatch.StartNew();
        var next = await NextAsync();
        await _projection.ProjectorAsync(async p =>
        {
            var checkpoint = (await p.ReadCheckpointAsync(Topic, Ct))!;
            await p.FinishRebuildAsync(Topic, checkpoint.NextOffset, checkpoint.Generation, next, Ct);
        });
        var finish = watch.Elapsed;
        Assert.Equal(ClassificationCount, _projection.Log.Of<ClassificationRightsUpsertedChange>().Count);

        // The properties the group may write, in plain SQL.
        var writable = await _projection.DbAsync(db => db.Database.SqlQueryRaw<int>(
            "SELECT count(*)::int AS \"Value\" FROM access_classification_rights r, jsonb_each_text(r.properties) p WHERE r.use_case_id = {0} AND r.user_group_id = ANY({1}) AND p.value = 'Write'",
            UseCase1, new[] { Planners }).SingleAsync(Ct));
        Assert.Equal(ClassificationCount * properties.Count(p => p.Right == AccessRights.Write), writable);

        var remove = await ApplyAsync(tombstones);
        Assert.Empty(await _projection.RowsAsync<Entities.ProjectedClassificationRights>());

        output.WriteLine($"add {upserts.Count} messages: {add.TotalSeconds:F2} s; again: {again.TotalSeconds:F2} s; rebuild: {rebuild.TotalSeconds:F2} s + end {finish.TotalSeconds:F2} s; remove: {remove.TotalSeconds:F2} s");
    }

    private Task StartRebuildAsync(string topicId) => _projection.ProjectorAsync(async p =>
        await p.StartRebuildAsync(Topic, topicId, 0, await p.ReadCheckpointAsync(Topic, Ct), Ct));

    private Task<long> NextAsync() => _projection.ProjectorAsync(async p => (await p.ReadCheckpointAsync(Topic, Ct))!.NextOffset);

    /// <summary>Applies the messages in reader batches, each in its own scope as the reader does.</summary>
    private async Task<TimeSpan> ApplyAsync(List<AccessMessage> messages)
    {
        var watch = Stopwatch.StartNew();
        for (var start = 0; start < messages.Count; start += BatchSize)
        {
            var batch = messages.Skip(start).Take(BatchSize).ToList();
            await _projection.ProjectorAsync(async p =>
            {
                var checkpoint = (await p.ReadCheckpointAsync(Topic, Ct))!;
                await p.ApplyAsync([new TopicBatch(Topic, checkpoint.NextOffset, checkpoint.NextOffset + batch.Count, checkpoint.Generation, checkpoint.Rebuilding, batch)], Ct);
            });
        }
        return watch.Elapsed;
    }
}
