// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.ComponentModel.DataAnnotations.Schema;
using Gaeco.Access.Projection.Entities;
using Gaeco.Access.Projection.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Gaeco.Access.Contracts;
using static Gaeco.Access.Projection.AccessProjectionModelBuilderExtensions;
using static Gaeco.Access.Projection.Internal.ProjectionDb;

namespace Gaeco.Access.Projection.Internal;

/// <summary>The key of a rights row: one message key of the rights topic.</summary>
internal readonly record struct RightsKey(Guid UseCaseId, Guid UserGroupId, string ClassificationIdentifier);

/// <summary>A decoded message of an access topic.</summary>
internal abstract record AccessMessage
{
    /// <summary>The message of an event.</summary>
    /// <exception cref="FormatException">An id is missing, or a user group has no path.</exception>
    public static AccessMessage From(AccessEvent accessEvent) => accessEvent switch
    {
        ClassificationRightsUpserted e => RightsMessage.Upserted(e),
        ClassificationRightsDeleted e => new RightsMessage(RightsMessage.KeyOf(e.UseCaseId, e.UserGroupId, e.ClassificationIdentifier), null, null, 0),
        UserGroupUpserted e => UserGroupMessage.Upserted(e),
        UserGroupDeleted e => new UserGroupMessage(UserGroupMessage.IdOf(e.UserGroupId), null, null),
        _ => throw new FormatException($"{accessEvent.GetType().Name} is no event of the access topics."),
    };
}

/// <summary>
/// A message of the rights topic: the key and its rights, or null rights to remove the key (a tombstone,
/// or an upsert with no known right left).
/// </summary>
/// <param name="Key">The key.</param>
/// <param name="Rights">One known right per property, ordered ordinally; null to remove the key.</param>
/// <param name="ContentHash">The <see cref="Internal.ContentHash"/> of <paramref name="Rights"/>; null to remove the key.</param>
/// <param name="Skipped">The entries of the upsert left out: no property identifier, or an unknown right.</param>
internal sealed record RightsMessage(RightsKey Key, IReadOnlyList<PropertyAccessRight>? Rights, string? ContentHash, int Skipped) : AccessMessage
{
    /// <summary>
    /// The reader rules of an upsert: entries without a property identifier and unknown rights are left
    /// out, a repeated property keeps its strongest right, and an upsert left with no right removes the key.
    /// </summary>
    public static RightsMessage Upserted(ClassificationRightsUpserted upserted)
    {
        var key = KeyOf(upserted.UseCaseId, upserted.UserGroupId, upserted.ClassificationIdentifier);
        var rights = new Dictionary<string, string>(StringComparer.Ordinal);
        var skipped = 0;
        // Null only if a body says so explicitly.
        foreach (var p in upserted.Properties ?? [])
        {
            if (p is null || string.IsNullOrEmpty(p.PropertyIdentifier) || !AccessRights.IsKnown(p.Right))
            {
                skipped++;
                continue;
            }
            rights[p.PropertyIdentifier] = AccessRights.Strongest(rights.GetValueOrDefault(p.PropertyIdentifier), p.Right)!;
        }
        var ordered = rights.OrderBy(r => r.Key, StringComparer.Ordinal).Select(r => new PropertyAccessRight(r.Key, r.Value)).ToList();
        return ordered.Count == 0 ? new RightsMessage(key, null, null, skipped) : new RightsMessage(key, ordered, Internal.ContentHash.Of(ordered), skipped);
    }

    /// <exception cref="FormatException">An id is missing.</exception>
    public static RightsKey KeyOf(Guid useCaseId, Guid userGroupId, string? classificationIdentifier)
    {
        if (useCaseId == Guid.Empty)
            throw new FormatException("Rights without a UseCaseId.");
        if (userGroupId == Guid.Empty)
            throw new FormatException("Rights without a UserGroupId.");
        if (string.IsNullOrEmpty(classificationIdentifier))
            throw new FormatException("Rights without a ClassificationIdentifier.");
        return new RightsKey(useCaseId, userGroupId, classificationIdentifier);
    }
}

/// <summary>
/// A message of the user group topic: the group and its state with its content hash, or a null state for
/// a tombstone.
/// </summary>
internal sealed record UserGroupMessage(Guid UserGroupId, UserGroupState? State, string? ContentHash) : AccessMessage
{
    /// <summary>The reader rules of an upsert: a path is required, an empty name takes the path.</summary>
    /// <exception cref="FormatException">The id or the path is missing.</exception>
    public static UserGroupMessage Upserted(UserGroupUpserted upserted)
    {
        if (string.IsNullOrEmpty(upserted.Path))
            throw new FormatException("A user group without a Path.");
        var name = string.IsNullOrEmpty(upserted.Name) ? upserted.Path : upserted.Name;
        var state = new UserGroupState(name, upserted.Path);
        return new UserGroupMessage(IdOf(upserted.UserGroupId), state, Internal.ContentHash.Of(state));
    }

    /// <exception cref="FormatException">The id is missing.</exception>
    public static Guid IdOf(Guid userGroupId) =>
        userGroupId == Guid.Empty ? throw new FormatException("A user group without a UserGroupId.") : userGroupId;
}

/// <summary>The content of a user group row, hashed for <see cref="ContentHash"/>.</summary>
internal sealed record UserGroupState(string Name, string Path);

/// <summary>The decoded messages of one topic in a polled batch, and the read position before and after them.</summary>
internal sealed record TopicBatch(string Topic, long From, long Next, long Generation, bool Rebuilding, IReadOnlyList<AccessMessage> Messages);

/// <summary>The key columns of a rights row.</summary>
internal interface IRightsKeyRow
{
    Guid UseCaseId { get; }

    Guid UserGroupId { get; }

    string ClassificationIdentifier { get; }
}

/// <summary>A rights key a statement returned.</summary>
internal sealed class RightsKeyRow : IRightsKeyRow
{
    [Column("use_case_id")]
    public Guid UseCaseId { get; set; }

    [Column("user_group_id")]
    public Guid UserGroupId { get; set; }

    [Column("classification_identifier")]
    public string ClassificationIdentifier { get; set; } = string.Empty;
}

/// <summary>A rights row the upsert wrote.</summary>
internal sealed class UpsertedRightsRow : IRightsKeyRow
{
    [Column("use_case_id")]
    public Guid UseCaseId { get; set; }

    [Column("user_group_id")]
    public Guid UserGroupId { get; set; }

    [Column("classification_identifier")]
    public string ClassificationIdentifier { get; set; } = string.Empty;

    [Column("is_new")]
    public bool IsNew { get; set; }
}

/// <summary>A rights key at the end of a rebuild: its state before the rebuild against its state now.</summary>
internal sealed class RightsNetChangeRow : IRightsKeyRow
{
    [Column("use_case_id")]
    public Guid UseCaseId { get; set; }

    [Column("user_group_id")]
    public Guid UserGroupId { get; set; }

    [Column("classification_identifier")]
    public string ClassificationIdentifier { get; set; } = string.Empty;

    [Column("changed")]
    public bool Changed { get; set; }

    [Column("was_absent")]
    public bool WasAbsent { get; set; }

    [Column("is_absent")]
    public bool IsAbsent { get; set; }

    [Column("properties")]
    public string? Properties { get; set; }
}

/// <summary>A user group row the upsert wrote.</summary>
internal sealed class UpsertedUserGroupRow
{
    [Column("user_group_id")]
    public Guid UserGroupId { get; set; }

    [Column("is_new")]
    public bool IsNew { get; set; }
}

/// <summary>A user group at the end of a rebuild: its state before the rebuild against its state now.</summary>
internal sealed class UserGroupNetChangeRow
{
    [Column("user_group_id")]
    public Guid UserGroupId { get; set; }

    [Column("changed")]
    public bool Changed { get; set; }

    [Column("was_absent")]
    public bool WasAbsent { get; set; }

    [Column("is_absent")]
    public bool IsAbsent { get; set; }

    [Column("name")]
    public string? Name { get; set; }

    [Column("path")]
    public string? Path { get; set; }
}

/// <summary>
/// Writes the projection: batches with their read positions, the start of a rebuild and its end.
/// </summary>
/// <remarks>
/// <para>
/// Every message holds the full state of its key, so within a batch only the last message per key
/// counts. Rows are written set-based (<c>unnest</c>, <c>ON CONFLICT</c>, <c>RETURNING</c>), each stamped
/// with the generation of the topic's checkpoint; a row with the same <see cref="ContentHash"/> gets only
/// that, and is no change. Then the handlers run once per topic with what changed, and <c>SaveChanges</c> writes
/// what they changed.
/// </para>
/// <para>
/// A rebuild runs no handlers while it reads. Before it first writes a key, it keeps the key's content
/// hash (null if absent) in the topic's rebuild table (<c>{prefix}classification_rights_rebuild</c>,
/// <c>{prefix}user_group_rebuild</c>). At its end it deletes the rows it did not write, keeping their hash
/// the same way, and then compares every kept hash with the row now: only the difference reaches the
/// handlers. The hashes commit with the data, so a crash loses nothing; the next rebuild keeps the
/// hashes already there.
/// </para>
/// </remarks>
internal sealed class AccessProjector<TDbContext>(
    TDbContext db,
    IEnumerable<IAccessProjectionHandler> handlers,
    IOptions<AccessProjectionOptions> options) : IAccessProjector
    where TDbContext : DbContext
{
    /// <summary>The most keys the end of a rebuild deletes or reports in one transaction.</summary>
    internal const int BlockSize = 1000;

    private const string RightsKeys = "use_case_id, user_group_id, classification_identifier";

    private readonly IAccessProjectionHandler[] _handlers = handlers.ToArray();
    private readonly AccessCheckpoints _checkpoints = new(db, options.Value.ConsumerGroup!);

    public Task<AccessCheckpoint?> ReadCheckpointAsync(string topic, CancellationToken ct) => _checkpoints.ReadAsync(topic, ct);

    /// <summary>Whether the projection holds rows of the topic.</summary>
    public Task<bool> HasRowsAsync(string topic, CancellationToken ct) => IsRights(topic)
        ? db.Set<ProjectedClassificationRights>().AnyAsync(ct)
        : db.Set<ProjectedUserGroup>().AnyAsync(ct);

    /// <inheritdoc cref="AccessCheckpoints.StartRebuildAsync"/>
    public Task<long> StartRebuildAsync(string topic, string? topicId, long from, AccessCheckpoint? seen, CancellationToken ct) =>
        db.InTransactionAsync(async token =>
        {
            var highest = IsRights(topic)
                ? await db.Set<ProjectedClassificationRights>().MaxAsync(r => (long?)EF.Property<long>(r, Generation), token)
                : await db.Set<ProjectedUserGroup>().MaxAsync(g => (long?)EF.Property<long>(g, Generation), token);
            return await _checkpoints.StartRebuildAsync(topic, topicId, from, seen, highest ?? 0, token);
        }, ct);

    /// <summary>Applies the batches and moves their read positions, in one transaction, with the handlers.</summary>
    /// <exception cref="CheckpointConflictException">Another reader moved a position.</exception>
    public Task ApplyAsync(IReadOnlyList<TopicBatch> batches, CancellationToken ct) => ApplyAsync(batches, new BatchTimings(), ct);

    /// <inheritdoc cref="ApplyAsync(IReadOnlyList{TopicBatch}, CancellationToken)"/>
    /// <param name="batches">The batches, one per topic.</param>
    /// <param name="timings">Collects where the time went.</param>
    /// <param name="ct">Cancellation token.</param>
    public async Task ApplyAsync(IReadOnlyList<TopicBatch> batches, BatchTimings timings, CancellationToken ct)
    {
        await db.InTransactionAsync(async token =>
        {
            timings.Start();
            foreach (var batch in batches)
            {
                // First: a second reader fails here, before it writes anything.
                await _checkpoints.MoveAsync(batch.Topic, batch.From, batch.Generation, batch.Rebuilding, batch.Next, endRebuild: false, token);
                var changes = await WriteAsync(batch.Topic, batch.Messages, batch.Generation, batch.Rebuilding, token);
                timings.Written(batch.Topic);
                await NotifyAsync(changes, token);
                timings.Handled();
            }
        }, ct);
        timings.Committed();
    }

    /// <summary>Tells the handlers that the reader is at the end of the topic and saves what they changed.</summary>
    public Task CaughtUpAsync(string topic, CancellationToken ct) => _handlers.Length == 0 ? Task.CompletedTask
        : db.InTransactionAsync(async token =>
        {
            foreach (var handler in _handlers)
                await handler.OnCaughtUpAsync(topic, token);
            await db.SaveChangesAsync(token);
        }, ct);

    /// <summary>Moves the read position past offsets without data.</summary>
    public Task SavePositionAsync(string topic, long from, long generation, long next, CancellationToken ct) =>
        db.InTransactionAsync(token => _checkpoints.MoveAsync(topic, from, generation, rebuilding: false, next, endRebuild: false, token), ct);

    /// <summary>
    /// Ends a rebuild at the end of the topic: deletes the rows it did not write, then reports the net
    /// change of each key, <see cref="BlockSize"/> per transaction; the last one sets the read position
    /// and ends the rebuild. A crash in between resumes here.
    /// </summary>
    /// <remarks>
    /// Each block first claims the checkpoint, unchanged: blocks of two readers cannot interleave, and
    /// the one that is no longer at <paramref name="from"/> fails.
    /// </remarks>
    public Task FinishRebuildAsync(string topic, long from, long generation, long next, CancellationToken ct)
    {
        Task ClaimAsync(CancellationToken token) => _checkpoints.MoveAsync(topic, from, generation, rebuilding: true, from, endRebuild: false, token);
        Task EndAsync(CancellationToken token) => _checkpoints.MoveAsync(topic, from, generation, rebuilding: true, next, endRebuild: true, token);
        return IsRights(topic)
            ? FinishRightsRebuildAsync(generation, ClaimAsync, EndAsync, ct)
            : FinishUserGroupsRebuildAsync(generation, ClaimAsync, EndAsync, ct);
    }

    async Task IAccessProjector.ApplyAsync(AccessEvent accessEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(accessEvent);
        var message = AccessMessage.From(accessEvent);
        await db.InTransactionAsync(async ct =>
        {
            var checkpoint = await _checkpoints.ReadAsync(accessEvent.Topic, ct);
            await NotifyAsync(await WriteAsync(accessEvent.Topic, [message], checkpoint?.Generation ?? 0, checkpoint?.Rebuilding ?? false, ct), ct);
        }, cancellationToken);
    }

    /// <summary>
    /// Writes the last message of each key of one topic. Returns what changed, in message order; nothing
    /// during a rebuild, which keeps the state before it instead.
    /// </summary>
    private Task<AccessChanges> WriteAsync(string topic, IReadOnlyList<AccessMessage> messages, long generation, bool rebuilding, CancellationToken ct) =>
        IsRights(topic)
            ? WriteRightsAsync(messages.OfType<RightsMessage>().ToList(), generation, rebuilding, ct)
            : WriteUserGroupsAsync(messages.OfType<UserGroupMessage>().ToList(), generation, rebuilding, ct);

    private async Task<AccessChanges> WriteRightsAsync(IReadOnlyList<RightsMessage> messages, long generation, bool rebuilding, CancellationToken ct)
    {
        var latest = LastPerKey(messages, m => m.Key);
        if (latest.Count == 0)
            return new AccessChanges();
        var table = db.Table<ProjectedClassificationRights>();

        if (rebuilding)
        {
            await db.Database.ExecuteSqlRawAsync($"""
                INSERT INTO {db.Table<ClassificationRightsRebuildEntry>()} ({RightsKeys}, content_hash)
                SELECT x.u, x.g, x.c, t.content_hash FROM unnest(@u, @g, @c) AS x(u, g, c)
                LEFT JOIN {table} t ON t.use_case_id = x.u AND t.user_group_id = x.g AND t.classification_identifier = x.c
                ON CONFLICT ({RightsKeys}) DO NOTHING
                """, KeyParameters(latest.Select(m => m.Key).ToList()), ct);
        }

        // A tombstone, or an upsert with no known right left.
        var removed = latest.Where(m => m.Rights is null).Select(m => m.Key).ToList();
        var deleted = removed.Count == 0 ? [] : (await db.Database.SqlQueryRaw<RightsKeyRow>($"""
            DELETE FROM {table} t USING unnest(@u, @g, @c) AS x(u, g, c)
            WHERE t.use_case_id = x.u AND t.user_group_id = x.g AND t.classification_identifier = x.c
            RETURNING t.use_case_id, t.user_group_id, t.classification_identifier
            """, KeyParameters(removed)).ToListAsync(ct)).Select(KeyOf).ToHashSet();

        // A changed or new row is written in full; an unchanged one gets only the generation, if it has another.
        var live = latest.Where(m => m.Rights is not null).ToList();
        var written = live.Count == 0 ? [] : (await db.Database.SqlQueryRaw<UpsertedRightsRow>($"""
            WITH x AS (
                SELECT x.u, x.g, x.c, x.p::jsonb AS p, x.h, t.use_case_id IS NULL AS is_new
                FROM unnest(@u, @g, @c, @p, @h) AS x(u, g, c, p, h)
                LEFT JOIN {table} t ON t.use_case_id = x.u AND t.user_group_id = x.g AND t.classification_identifier = x.c),
            written AS (
                INSERT INTO {table} AS t ({RightsKeys}, properties, content_hash, updated_at, generation)
                SELECT x.u, x.g, x.c, x.p, x.h, now(), @gen FROM x
                ON CONFLICT ({RightsKeys}) DO UPDATE SET properties = excluded.properties, content_hash = excluded.content_hash,
                    updated_at = excluded.updated_at, generation = excluded.generation
                WHERE t.content_hash IS DISTINCT FROM excluded.content_hash
                RETURNING {RightsKeys}),
            stamped AS (
                UPDATE {table} t SET generation = @gen FROM x
                WHERE t.use_case_id = x.u AND t.user_group_id = x.g AND t.classification_identifier = x.c AND t.generation <> @gen
                    AND NOT EXISTS (SELECT 1 FROM written w
                        WHERE w.use_case_id = x.u AND w.user_group_id = x.g AND w.classification_identifier = x.c))
            SELECT x.u AS use_case_id, x.g AS user_group_id, x.c AS classification_identifier, x.is_new
            FROM x JOIN written w ON w.use_case_id = x.u AND w.user_group_id = x.g AND w.classification_identifier = x.c
            """,
            [.. KeyParameters(live.Select(m => m.Key).ToList()),
                Parameter("p", live.Select(m => PropertiesJson.Write(m.Rights!)).ToArray()),
                Parameter("h", live.Select(m => m.ContentHash!).ToArray()),
                Parameter("gen", generation)]).ToListAsync(ct)).ToDictionary(KeyOf, r => r.IsNew);

        if (rebuilding)
            return new AccessChanges();
        return new AccessChanges
        {
            UpsertedClassificationRights = live.Where(m => written.ContainsKey(m.Key))
                .Select(m => new ClassificationRightsUpsertedChange
                {
                    UseCaseId = m.Key.UseCaseId,
                    UserGroupId = m.Key.UserGroupId,
                    ClassificationIdentifier = m.Key.ClassificationIdentifier,
                    IsNew = written[m.Key],
                    Properties = m.Rights!,
                })
                .ToList(),
            DeletedClassificationRights = removed.Where(deleted.Contains).Select(DeletedChange).ToList(),
        };
    }

    private async Task<AccessChanges> WriteUserGroupsAsync(IReadOnlyList<UserGroupMessage> messages, long generation, bool rebuilding, CancellationToken ct)
    {
        var latest = LastPerKey(messages, m => m.UserGroupId);
        if (latest.Count == 0)
            return new AccessChanges();
        var table = db.Table<ProjectedUserGroup>();

        if (rebuilding)
        {
            await db.Database.ExecuteSqlRawAsync($"""
                INSERT INTO {db.Table<UserGroupRebuildEntry>()} (user_group_id, content_hash)
                SELECT x.id, t.content_hash FROM unnest(@ids) AS x(id) LEFT JOIN {table} t ON t.user_group_id = x.id
                ON CONFLICT (user_group_id) DO NOTHING
                """, [Parameter("ids", latest.Select(m => m.UserGroupId).ToArray())], ct);
        }

        var tombstones = latest.Where(m => m.State is null).Select(m => m.UserGroupId).ToArray();
        var deleted = tombstones.Length == 0 ? [] : (await db.Database.SqlQueryRaw<Guid>(
            $"""DELETE FROM {table} WHERE user_group_id = ANY(@ids) RETURNING user_group_id AS "Value" """,
            Parameter("ids", tombstones)).ToListAsync(ct)).ToHashSet();

        var live = latest.Where(m => m.State is not null).ToArray();
        var written = live.Length == 0 ? [] : (await db.Database.SqlQueryRaw<UpsertedUserGroupRow>($"""
            WITH x AS (
                SELECT x.id, x.name, x.path, x.h, t.user_group_id IS NULL AS is_new
                FROM unnest(@ids, @names, @paths, @hashes) AS x(id, name, path, h)
                LEFT JOIN {table} t ON t.user_group_id = x.id),
            written AS (
                INSERT INTO {table} AS t (user_group_id, name, path, content_hash, updated_at, generation)
                SELECT x.id, x.name, x.path, x.h, now(), @gen FROM x
                ON CONFLICT (user_group_id) DO UPDATE SET name = excluded.name, path = excluded.path,
                    content_hash = excluded.content_hash, updated_at = excluded.updated_at, generation = excluded.generation
                WHERE t.content_hash IS DISTINCT FROM excluded.content_hash
                RETURNING t.user_group_id),
            stamped AS (
                UPDATE {table} t SET generation = @gen FROM x
                WHERE t.user_group_id = x.id AND t.generation <> @gen AND x.id NOT IN (SELECT user_group_id FROM written))
            SELECT x.id AS user_group_id, x.is_new FROM x JOIN written w ON w.user_group_id = x.id
            """,
            Parameter("ids", live.Select(m => m.UserGroupId).ToArray()),
            Parameter("names", live.Select(m => m.State!.Name).ToArray()),
            Parameter("paths", live.Select(m => m.State!.Path).ToArray()),
            Parameter("hashes", live.Select(m => m.ContentHash!).ToArray()),
            Parameter("gen", generation)).ToListAsync(ct)).ToDictionary(r => r.UserGroupId, r => r.IsNew);

        if (rebuilding)
            return new AccessChanges();
        return new AccessChanges
        {
            UpsertedUserGroups = live.Where(m => written.ContainsKey(m.UserGroupId))
                .Select(m => new UserGroupUpsertedChange { UserGroupId = m.UserGroupId, Name = m.State!.Name, Path = m.State.Path, IsNew = written[m.UserGroupId] })
                .ToList(),
            DeletedUserGroups = tombstones.Where(deleted.Contains).Select(id => new UserGroupDeletedChange { UserGroupId = id }).ToList(),
        };
    }

    private async Task FinishRightsRebuildAsync(long generation, Func<CancellationToken, Task> claimAsync, Func<CancellationToken, Task> endAsync, CancellationToken ct)
    {
        var table = db.Table<ProjectedClassificationRights>();
        var rebuild = db.Table<ClassificationRightsRebuildEntry>();
        const string order = "ORDER BY use_case_id, user_group_id, classification_identifier COLLATE \"C\"";

        // Keyset paging: each block starts after the last one, so deleted rows are not scanned again.
        RightsKey? after = null;
        while (true)
        {
            var gone = await db.InTransactionAsync(async token =>
            {
                await claimAsync(token);
                return await db.Database.SqlQueryRaw<RightsKeyRow>($"""
                    WITH gone AS (
                        DELETE FROM {table} AS t WHERE ({RightsKeys}) IN (
                            SELECT {RightsKeys} FROM {table} WHERE generation < @gen {RightsAfter(after)} {order} LIMIT {BlockSize})
                        RETURNING t.use_case_id, t.user_group_id, t.classification_identifier, t.content_hash),
                    kept AS (
                        INSERT INTO {rebuild} ({RightsKeys}, content_hash) SELECT {RightsKeys}, content_hash FROM gone
                        ON CONFLICT ({RightsKeys}) DO NOTHING)
                    SELECT {RightsKeys} FROM gone {order}
                    """, [Parameter("gen", generation), .. RightsAfterParameters(after)]).ToListAsync(token);
            }, ct);
            if (gone.Count < BlockSize)
                break;
            after = KeyOf(gone[^1]);
        }

        after = null;
        while (true)
        {
            var rows = await db.InTransactionAsync(async token =>
            {
                await claimAsync(token);
                var rows = await db.Database.SqlQueryRaw<RightsNetChangeRow>($"""
                    WITH done AS (
                        DELETE FROM {rebuild} AS r WHERE ({RightsKeys}) IN (
                            SELECT {RightsKeys} FROM {rebuild} WHERE true {RightsAfter(after)} {order} LIMIT {BlockSize})
                        RETURNING r.use_case_id, r.user_group_id, r.classification_identifier, r.content_hash)
                    SELECT d.use_case_id, d.user_group_id, d.classification_identifier,
                        d.content_hash IS DISTINCT FROM t.content_hash AS changed,
                        d.content_hash IS NULL AS was_absent, t.use_case_id IS NULL AS is_absent, t.properties::text AS properties
                    FROM done d LEFT JOIN {table} t
                        ON t.use_case_id = d.use_case_id AND t.user_group_id = d.user_group_id AND t.classification_identifier = d.classification_identifier
                    ORDER BY d.use_case_id, d.user_group_id, d.classification_identifier COLLATE "C"
                    """, RightsAfterParameters(after)).ToListAsync(token);
                var changed = rows.Where(r => r.Changed).ToList();
                await NotifyAsync(new AccessChanges
                {
                    UpsertedClassificationRights = changed.Where(r => !r.IsAbsent)
                        .Select(r => new ClassificationRightsUpsertedChange
                        {
                            UseCaseId = r.UseCaseId,
                            UserGroupId = r.UserGroupId,
                            ClassificationIdentifier = r.ClassificationIdentifier,
                            IsNew = r.WasAbsent,
                            Properties = PropertiesJson.Read(r.Properties!),
                        })
                        .ToList(),
                    DeletedClassificationRights = changed.Where(r => r.IsAbsent).Select(r => DeletedChange(KeyOf(r))).ToList(),
                }, token);
                if (rows.Count < BlockSize)
                    await endAsync(token);
                return rows;
            }, ct);
            if (rows.Count < BlockSize)
                return;
            after = KeyOf(rows[^1]);
        }
    }

    private async Task FinishUserGroupsRebuildAsync(long generation, Func<CancellationToken, Task> claimAsync, Func<CancellationToken, Task> endAsync, CancellationToken ct)
    {
        var table = db.Table<ProjectedUserGroup>();
        var rebuild = db.Table<UserGroupRebuildEntry>();

        Guid? after = null;
        while (true)
        {
            var gone = await db.InTransactionAsync(async token =>
            {
                await claimAsync(token);
                return await db.Database.SqlQueryRaw<Guid>($"""
                    WITH gone AS (
                        DELETE FROM {table} AS t WHERE t.user_group_id IN (
                            SELECT user_group_id FROM {table} WHERE generation < @gen {UserGroupAfter(after)} ORDER BY user_group_id LIMIT {BlockSize})
                        RETURNING t.user_group_id, t.content_hash),
                    kept AS (
                        INSERT INTO {rebuild} (user_group_id, content_hash) SELECT user_group_id, content_hash FROM gone
                        ON CONFLICT (user_group_id) DO NOTHING)
                    SELECT user_group_id AS "Value" FROM gone ORDER BY user_group_id
                    """, [Parameter("gen", generation), .. UserGroupAfterParameter(after)]).ToListAsync(token);
            }, ct);
            if (gone.Count < BlockSize)
                break;
            after = gone[^1];
        }

        after = null;
        while (true)
        {
            var rows = await db.InTransactionAsync(async token =>
            {
                await claimAsync(token);
                var rows = await db.Database.SqlQueryRaw<UserGroupNetChangeRow>($"""
                    WITH done AS (
                        DELETE FROM {rebuild} AS r WHERE r.user_group_id IN (
                            SELECT user_group_id FROM {rebuild} WHERE true {UserGroupAfter(after)} ORDER BY user_group_id LIMIT {BlockSize})
                        RETURNING r.user_group_id, r.content_hash)
                    SELECT d.user_group_id, d.content_hash IS DISTINCT FROM t.content_hash AS changed,
                        d.content_hash IS NULL AS was_absent, t.user_group_id IS NULL AS is_absent, t.name, t.path
                    FROM done d LEFT JOIN {table} t ON t.user_group_id = d.user_group_id
                    ORDER BY d.user_group_id
                    """, UserGroupAfterParameter(after)).ToListAsync(token);
                var changed = rows.Where(r => r.Changed).ToList();
                await NotifyAsync(new AccessChanges
                {
                    UpsertedUserGroups = changed.Where(r => !r.IsAbsent)
                        .Select(r => new UserGroupUpsertedChange { UserGroupId = r.UserGroupId, Name = r.Name!, Path = r.Path!, IsNew = r.WasAbsent })
                        .ToList(),
                    DeletedUserGroups = changed.Where(r => r.IsAbsent).Select(r => new UserGroupDeletedChange { UserGroupId = r.UserGroupId }).ToList(),
                }, token);
                if (rows.Count < BlockSize)
                    await endAsync(token);
                return rows;
            }, ct);
            if (rows.Count < BlockSize)
                return;
            after = rows[^1].UserGroupId;
        }
    }

    /// <summary>The last message of each key, in the order of these last messages.</summary>
    internal static List<T> LastPerKey<T, TKey>(IReadOnlyList<T> messages, Func<T, TKey> key) where TKey : notnull
    {
        var seen = new HashSet<TKey>();
        var last = new List<T>(messages.Count);
        for (var i = messages.Count - 1; i >= 0; i--)
        {
            if (seen.Add(key(messages[i])))
                last.Add(messages[i]);
        }
        last.Reverse();
        return last;
    }

    private static bool IsRights(string topic) => topic switch
    {
        AccessTopics.ClassificationRights => true,
        AccessTopics.UserGroups => false,
        _ => throw new ArgumentException($"{topic} is no access topic.", nameof(topic)),
    };

    private static RightsKey KeyOf(IRightsKeyRow row) => new(row.UseCaseId, row.UserGroupId, row.ClassificationIdentifier);

    private static ClassificationRightsDeletedChange DeletedChange(RightsKey key) => new()
    {
        UseCaseId = key.UseCaseId,
        UserGroupId = key.UserGroupId,
        ClassificationIdentifier = key.ClassificationIdentifier,
    };

    /// <summary>The keys as the parameters <c>@u</c>, <c>@g</c> and <c>@c</c>.</summary>
    private static object[] KeyParameters(IReadOnlyList<RightsKey> keys) =>
    [
        Parameter("u", keys.Select(k => k.UseCaseId).ToArray()),
        Parameter("g", keys.Select(k => k.UserGroupId).ToArray()),
        Parameter("c", keys.Select(k => k.ClassificationIdentifier).ToArray()),
    ];

    /// <summary>The keyset condition of a block after <paramref name="after"/>, parameters <c>@after_u</c>, <c>@after_g</c>, <c>@after_c</c>.</summary>
    private static string RightsAfter(RightsKey? after) => after is null ? "" : $"AND ({RightsKeys}) > (@after_u, @after_g, @after_c)";

    private static object[] RightsAfterParameters(RightsKey? after) => after is not { } key ? [] :
        [Parameter("after_u", key.UseCaseId), Parameter("after_g", key.UserGroupId), Parameter("after_c", key.ClassificationIdentifier)];

    private static string UserGroupAfter(Guid? after) => after is null ? "" : "AND user_group_id > @after";

    private static object[] UserGroupAfterParameter(Guid? after) => after is null ? [] : [Parameter("after", after.Value)];

    /// <summary>Runs the handlers, in registration order, on what a batch changed and saves what they changed.</summary>
    private async Task NotifyAsync(AccessChanges changes, CancellationToken ct)
    {
        if (_handlers.Length == 0 || changes.IsEmpty)
            return;
        foreach (var handler in _handlers)
            await handler.OnBatchAppliedAsync(changes, ct);
        // What the handlers changed through the shared DbContext.
        await db.SaveChangesAsync(ct);
    }
}
