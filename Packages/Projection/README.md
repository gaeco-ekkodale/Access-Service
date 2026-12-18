# Gaeco.Access.Projection

Keeps a projection of the gaeco access rights and user groups (package `Gaeco.Access.Contracts`, topics
`ekkodale.gaeco.core-access.public.classificationrights` and `ekkodale.gaeco.core-access.public.usergroups`) in
the consuming service's own PostgreSQL database. It follows the reading rules of the gaeco event
contract ([`docs/developer/06-contract.md`](https://github.com/gaeco-ekkodale/core-event-router/blob/main/docs/developer/06-contract.md)
in the core-event-router repository); nothing in it is needed to read the topics with any other Kafka client.

## Installation

The package is published to GitHub Packages (gaeco-ekkodale,
`https://nuget.pkg.github.com/gaeco-ekkodale/index.json`, source mapping `Gaeco.*`); restoring needs a
GitHub token with `read:packages`. Credentials never go into a committed `nuget.config`. It targets .NET 10, EF Core 10
and PostgreSQL (`Npgsql.EntityFrameworkCore.PostgreSQL`) and brings `Gaeco.Access.Contracts` along.

```xml
<PackageReference Include="Gaeco.Access.Projection" Version="..." />
```

## Setup

```csharp
builder.Services.AddDbContext<MyDbContext>(o => o.UseNpgsql(connectionString));
builder.Services.AddAccessProjection<MyDbContext>(o =>
{
    o.ConsumerGroup = "app-my-service.access";               // also the Kafka client id
    o.BootstrapServers = builder.Configuration["KAFKA_ADDRESS"];
    o.ConfigureKafka = config => { /* SASL/OAUTHBEARER login, see the contract */ };
});
builder.Services.AddAccessProjectionHandler<MyHandler>();    // optional, any number

// MyDbContext.OnModelCreating
modelBuilder.ApplyAccessProjection(tablePrefix: "access_", schema: null);
```

Then add a migration. `ConsumerGroup` and `BootstrapServers` are required. One projection per
service, and **one running reader per database**: a second reader on the same database fails each
batch it tries to save and restarts (see the checkpoint below), so it never applies anything twice.

## Tables

Names are snake_case; the prefix is lowercase letters, digits and `_`, ending with `_`. Constraints
have EF's default names. There are no foreign keys.

| Table | Columns |
|---|---|
| `{prefix}classification_rights` | `use_case_id` and `user_group_id` (`uuid`), `classification_identifier` (`COLLATE "C"`): the key, one row per message key; `properties` (`jsonb`), `updated_at` (when the content last changed), `content_hash` and `generation` (no properties); index on `classification_identifier` |
| `{prefix}user_group` | `user_group_id` (`uuid`, key), `name`, `path` (`COLLATE "C"`, index), `updated_at`, `content_hash` and `generation` (no properties) |
| `{prefix}checkpoint` | `topic` (`COLLATE "C"`) and `partition` (key), `next_offset`, `topic_id`, `generation`, `rebuilding`, `consumer_group` (information), `updated_at` |
| `{prefix}classification_rights_rebuild` | the key of the rights, `content_hash`; the state before a running rebuild, empty otherwise |
| `{prefix}user_group_rebuild` | `user_group_id` (key), `content_hash`; the same for the user groups |

`properties` holds the rights of one key as an object from property identifier to right, e.g.
`{"Pset_WallCommon.FireRating": "Write", "Pset_WallCommon.IsExternal": "Read"}`; the entity reads it as
a list ordered ordinally by property identifier. A migration that rewrites a table should end with
`ANALYZE` of it.

## How it reads

- `isolation.level=read_committed`, `auto.offset.reset=error`, `enable.partition.eof=true`,
  `enable.auto.offset.store=false`, `fetch.queue.backoff.ms=0`, `fetch.wait.max.ms=5000`,
  `client.id` = the consumer group.
  These settings are applied after `ConfigureKafka`, so the service cannot change them; it adds the
  login and, if it must, other settings such as the fetch sizes.
  The reader assigns partition 0 of both topics itself; there is no group rebalance. librdkafka's log
  and errors go to `ILogger`, as the state of the connection rather than each event: one warning when
  the reader's clients lose every broker (`Local_AllBrokersDown`) and one information when the broker
  answers again (a message, the end of a partition or an admin request). librdkafka reconnects by
  itself; its failed attempts (`Local_Transport`, `Local_Resolve`, `Local_TimedOut`, log facilities
  `FAIL`, `ERROR`, `OIDC`) are logged at `Debug`. Fatal errors are always logged, login and ACL
  errors at `Error` and other errors at `Warning`, each once until its message changes or the broker
  is reached again.
- **Position.** Per topic, the next offset, the Kafka topic id and the rebuild generation are stored
  in `{prefix}checkpoint`, in the same transaction as the data. Each save is conditional on the
  checkpoint as the reader last saw it (position, generation, rebuild mark); if another reader changed
  it, the transaction rolls back and the reader starts over. After saving, the reader stores the
  offset in the client, which commits it to the consumer group for monitoring only.
- **Batches.** Up to 2000 messages or 16 MB of what is fetched already, over both topics, in one
  transaction. Per key the last message of the batch counts: an upsert writes the key, a tombstone
  (null value) deletes it. Writes are set-based (`unnest`, `INSERT … ON CONFLICT … DO UPDATE … WHERE
  content_hash IS DISTINCT FROM`, `DELETE … USING unnest`, `RETURNING`) through the DbContext, so its
  logging, command timeout and interceptors apply; one statement per kind of write and topic, no query
  per key.
- **Unchanged content.** Every row stores `content_hash`, the SHA-256 of its projected content as
  JSON (the rights after the reader rules; the name and path of a group). An upsert with the stored
  hash only takes the current generation and is no change, however its body is written: the order of
  its entries, entries the reader rules leave out and properties the reader does not project make no
  difference. The end of a rebuild compares the same hashes.
- **Decoding.** `AccessEventJson.Read(key, ce_type, value)` of the contract package. The key is the
  identity: a body without an id takes it from the key, a body with another id is skipped. A message
  that cannot be decoded (no key, an upsert with a key of neither topic, no JSON, an event of the other
  topic, an empty id, a user group without a path) is logged as an error and skipped. The type comes
  before the key: a message of a newer contract version (an unknown `ce_type` whatever its key, or a
  tombstone whose key is of neither topic) is skipped with a debug log. Both log
  `Skipping {TopicPartitionOffset} ({EventType}, key {Key}): {Reason}`.
- **Reader rules** (the contract leaves them to the reader):
  - A property entry without a property identifier, or with a right other than `Read` or `Write`
    (a newer contract version), is left out; a debug log counts them.
  - A property listed more than once keeps its strongest right (`Write` over `Read`).
  - An upsert with no right left is the same as a tombstone: the key is deleted.
  - A user group without a name takes its path as name.
  - Every message stands on its own: there is no order between keys and no relation between the
    topics; a group's rights are removed by their own tombstones.
- **Batch log.** Every applied batch is logged at `Information`: its messages and milliseconds,
  split into decoding, writing, handlers and commit, and per topic the messages, tombstones and
  write time.
- **Rebuild.** A topic without a stored position, with another topic id, with a position outside the
  partition, or with unread messages older than its `delete.retention.ms` (`offsetsForTimes`; compaction
  may have removed tombstones among them) is read again from its start under a new generation. The rows stay readable meanwhile
  and no handler runs. At the end of the committed data, the keys the rebuild did not write are
  deleted, 1000 per transaction, and the handlers get the net change of every key against the state
  before the rebuild, 1000 per call. An interrupted rebuild resumes at its stored position, unless its
  unread messages are older than `delete.retention.ms`; then it starts over. The state before it is
  kept in the rebuild tables and survives a crash.
- **Empty topic.** A rebuild that reaches the end without having read a message (aborted
  transactions read nothing; tombstones, unknown and malformed messages count) never deletes rows:
  it keeps them while there are any, with `Rebuilding` true and `CaughtUp` false, and waits for
  messages, e.g. after Kafka lost its data, until core-access republishes. A topic that does not
  exist counts the same way; the reader looks for it again after 1, 2, 4 … up to 60 s.
- **Broker requests.** The reader asks the broker only when it assigns a topic: on start, on restart
  and when a missing topic appears. The watermarks and `offsetsForTimes` come from the consumer; the
  topic id (`DescribeTopics`) and `delete.retention.ms` (`DescribeConfigs`) from an admin client on
  the consumer's connection and login (`DependentAdminClientBuilder`), with no settings of its own.
  On that connection a request waits behind a fetch the broker holds, up to `fetch.wait.max.ms`. An
  idle reader keeps one fetch open, which the broker answers as soon as data arrives, or empty after
  `fetch.wait.max.ms`. A topic is at its end once the reader has consumed up to the high watermark of
  the last fetch answer (with an open transaction, at the end event).
- **Topic id.** The reader compares the topic id with the stored one when it assigns the topic, and
  only then; never on a timer. A topic recreated empty or shorter than the read position fails the
  next fetch (offset out of range); a deleted topic reaches the client's error handler after
  `topic.metadata.propagation.max.ms` (30 s, `UnknownTopicOrPart` or `Local_UnknownPartition`). Both
  restart the reader, which compares the topic id again.
- **Restart.** A read position outside the partition, or a topic deleted or recreated, restarts the
  reader, which then decides as on start. Any other failure, i.e. a database error or a handler that
  throws, restarts it after 1, 2, 4 … up to 60 s; `LastError` shows it.

## Hooks

`IAccessProjectionHandler` (scoped) has `OnBatchAppliedAsync(AccessChanges, CancellationToken)`,
called once per topic and batch, so a call holds either rights or user groups:

| List | Holds |
|---|---|
| `UpsertedClassificationRights` | `ClassificationRightsUpsertedChange`: the key, `IsNew`, `Properties`; not unchanged content. |
| `DeletedClassificationRights` | `ClassificationRightsDeletedChange`: deleted by a tombstone, an upsert with no right left, or not found by a rebuild. |
| `UpsertedUserGroups` | `UserGroupUpsertedChange`: a group created, renamed or moved (`IsNew`). |
| `DeletedUserGroups` | `UserGroupDeletedChange`: deleted by a tombstone or not found by a rebuild. |

- One call per topic and applied batch, with each list in message order; a batch that changes
  nothing raises no call. The end of a rebuild reports net changes in key order, up to 1000 per call.
- The changes are kept per kind, so the order between the lists is not kept: a batch that deletes
  the rights of one key and writes those of another reports both, but not which came first. Each key
  appears in one list at most, with its last message of the batch.
- The call runs after the batch is saved, in its scope and transaction: queries through the injected
  DbContext see the projection as the batch leaves it, and what the handler changes through it is
  saved after the last handler and commits with the batch and its positions, or not at all.
- A handler that throws rolls the batch back and the reader restarts; side effects outside the
  database must be idempotent.
- `OnCaughtUpAsync(topic, CancellationToken)` (optional) is called each time the reader reaches the end
  of a topic, also after a start and at the end of a rebuild. A publication is one Kafka transaction
  and becomes readable as a whole, but may be applied in several batches; at the end the projection
  holds each of them in full. The call runs before `CaughtUp` turns true, in a transaction of its own;
  what the handler changes through the DbContext is saved after the last handler. It comes more than
  once for the same state, and a handler that throws restarts the reader, which calls again.
- An exception thrown by a hook rolls back the batch; Npgsql classes some exceptions (for example a `TimeoutException`)
  as transient, so it reaches the caller wrapped in an `InvalidOperationException` — use `GetBaseException()` to see it.
  With `EnableRetryOnFailure` the whole batch, hooks included, is retried.

```csharp
builder.Services.AddAccessProjectionHandler<VisibleRightsHandler>();

public sealed class VisibleRightsHandler(MyDbContext db) : IAccessProjectionHandler
{
    public async Task OnBatchAppliedAsync(AccessChanges changes, CancellationToken cancellationToken)
    {
        foreach (var rights in changes.DeletedClassificationRights)
            await db.VisibleProperties
                .Where(v => v.UseCaseId == rights.UseCaseId && v.UserGroupId == rights.UserGroupId
                    && v.ClassificationIdentifier == rights.ClassificationIdentifier)
                .ExecuteDeleteAsync(cancellationToken);
    }
}
```

## Queries

`IAccessCatalog` (scoped) merges a user's groups in SQL: per property the strongest right of any group.
Results are ordered ordinally (collation "C") by classification, then property.

| Method | Returns |
|---|---|
| `GetEffectiveRightsAsync(useCaseId, userGroupIds[, classification(s)])` | the rights, groups merged |
| `StreamEffectiveRightsAsync(useCaseId, userGroupIds)` | the same, 100 classifications at a time |
| `GetGroupRightsAsync(useCaseId, userGroupId)` | the rights of one group |
| `StreamRightsAsync([useCaseId], [userGroupIds], [classifications])` | the rows as stored, groups apart, streamed; e.g. by classification across use cases |
| `GetUseCaseIdsAsync(userGroupIds)` | the use cases in which any of the groups has a right |
| `ResolveUserGroupIdsAsync(groupClaims)` | the ids of the groups a `groups` claim names (paths, or top-level names) |
| `GetUserGroupsAsync()` | all groups, ordered by path |

`IAccessQueries` (scoped) exposes `ClassificationRights` and `UserGroups` as untracked `IQueryable`s of
the same DbContext, so they join with the service's own tables in one SQL query. Only the package
writes the tables. `classification_identifier` and `path` are `COLLATE "C"`: compare them with text
columns of the same collation, or the join cannot use the index.

```csharp
// The groups with any right on IfcWall in use case U, with their paths.
var groups = await (
    from rights in accessQueries.ClassificationRights
    join g in accessQueries.UserGroups on rights.UserGroupId equals g.UserGroupId
    where rights.UseCaseId == useCaseId && rights.ClassificationIdentifier == "IfcWall"
    orderby g.Path
    select new { g.UserGroupId, g.Path }).ToListAsync(cancellationToken);

// The service's own elements of a classification the groups can see in use case U.
var visible = await db.Elements
    .Where(e => accessQueries.ClassificationRights.Any(r => r.UseCaseId == useCaseId
        && groupIds.Contains(r.UserGroupId) && r.ClassificationIdentifier == e.Classification))
    .ToListAsync(cancellationToken);
```

The properties are `jsonb` and filter in SQL with the Npgsql JSON functions:

```csharp
// Rights rows that grant anything on a property: properties ? 'Pset_WallCommon.FireRating'
var any = accessQueries.ClassificationRights
    .Where(r => EF.Functions.JsonExists(r.Properties, "Pset_WallCommon.FireRating"));

// Rights rows that grant Write on it: properties @> '{"Pset_WallCommon.FireRating": "Write"}'
var writers = accessQueries.ClassificationRights
    .Where(r => EF.Functions.JsonContains(r.Properties, """{"Pset_WallCommon.FireRating": "Write"}"""));
```

```sql
-- The properties groups $2 may write in use case $1, in plain SQL.
SELECT DISTINCT r.classification_identifier, p.key AS property_identifier
FROM access_classification_rights r, jsonb_each_text(r.properties) p
WHERE r.use_case_id = $1 AND r.user_group_id = ANY($2) AND p.value = 'Write';
```

A filter on a property across all use cases scans the table; should a service need it often, a GIN
index on `properties` (`jsonb_path_ops`) in its own migration serves `@>`.

For tests, `Gaeco.Access.Projection.Testing.IAccessProjector` (scoped) applies an event without
Kafka, handlers included: `ApplyAsync(new ClassificationRightsUpserted { … })`,
`ApplyAsync(new ClassificationRightsDeleted { … })`, `ApplyAsync(new UserGroupUpserted { … })`,
`ApplyAsync(new UserGroupDeleted { … })`. The tests register it with
`services.AddAccessProjector<TDbContext>()` after `AddAccessProjection`; a service does not. For tests
only; not while the reader runs.

## Progress

`IAccessProjectionProgress.Current` (singleton): `Topics` (per topic `Position`, `Pending`,
`Rebuilding`, `CaughtUp`) and over both topics `CaughtUp`, `Rebuilding`, `Pending` and `LastError`.

- `Position` is the read position saved with the data; `Pending` the client's cached high watermark
  minus it, 0 when caught up.
- `CaughtUp` is true only while the saved position is the end of the committed data (partition EOF
  under `read_committed`): at the end the reader saves the end offset, past the commit marker. It is
  false from the moment the reader has read past that end until it saved the batch. The
  core-access writes one action per transaction, so every action seen is then complete. Check it
  before treating a missing right or group as final.
- `LastError` is the error that last restarted the reader, null again once it saves.

`Changed` is raised after `Current` changed, on the reader's thread; a handler returns at once. One
that throws is logged; the other handlers and the reader go on. A service that sends the progress to
its clients wakes its sender there and sends at most every 500 ms, rather than comparing `Current` on
a timer:

```csharp
progress.Changed += (_, _) => signal.Writer.TryWrite(true); // a Channel<bool> of capacity 1, DropWrite
```

## Memory

The reader holds one batch (at most 2000 messages or 16 MB) and the client's fetch queue (16 MB). It
reads no rows to write a batch; the end of a rebuild works in blocks of 1000 keys in the database.
`StreamEffectiveRightsAsync` and `StreamRightsAsync` read a use case without holding it whole.

## Limitations

- PostgreSQL only.
- One running reader per database; more readers on one database only take turns.
- Partition 0 only; the topics have one partition by contract.
- A rebuild reads every message the topic still holds, compacted or not, so it takes longer than the
  number of keys suggests.
