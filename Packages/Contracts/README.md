# Gaeco.Access.Contracts

The Kafka contract of core-access: the rights a user group has on the properties of a
classification within a use case, and the user groups. A service keeps them in its own database
instead of asking core-access on every request. The platform rules (headers, keys, JSON,
reading compacted topics, the catch-up rule) are in the gaeco event contract,
[`docs/developer/06-contract.md`](https://github.com/gaeco-ekkodale/core-event-router/blob/main/docs/developer/06-contract.md) in
the core-event-router repository; this page lists what is specific to these two topics.
`Gaeco.Access.Projection` keeps them in a PostgreSQL database with EF Core.

## Topics

| Topic | Key | `ce_type` upsert / tombstone |
|---|---|---|
| `ekkodale.gaeco.core-access.public.classificationrights` (`AccessTopics.ClassificationRights`) | `<useCaseId>/<userGroupId>/<classification>` | `ClassificationRightsUpserted` / `ClassificationRightsDeleted` |
| `ekkodale.gaeco.core-access.public.usergroups` (`AccessTopics.UserGroups`) | `<userGroupId>` | `UserGroupUpserted` / `UserGroupDeleted` |

- **Compacted, one partition** (`AccessTopics.Partitions`, `AccessTopics.Configs`):
  `cleanup.policy=compact`, `delete.retention.ms=604800000` (tombstones stay 7 days), `segment.ms`
  and `max.compaction.lag.ms` = 1 hour, so a rebuild reads little history.
- **One writer:** core-access, with one transactional id per topic: `core-access.rights` for the
  rights, `core-access.usergroups` for the user groups. It creates the topics and corrects their
  settings when it starts. One action of the service is one Kafka transaction on one topic, e.g. saving
  the rights of a user group in a use case changes many classifications, which commit together; there
  are no end markers.
- **Republish.** If a topic is recreated or disagrees with the core-access database (e.g. after a
  restore), the service publishes its state again, one transaction per topic: an upsert per key that
  differs, a tombstone per key it no longer has. A reader rebuilding a topic from the start thus ends
  its rebuild with the whole state.

## Keys

- `AccessEventKeys.ClassificationRights(useCaseId, userGroupId, classificationIdentifier)`: the ids in
  the `D` format, the classification identifier percent-encoded (every UTF-8 byte except
  `A-Z a-z 0-9 - _ . ~` becomes `%XX`), joined by `/`.
- `AccessEventKeys.UserGroup(userGroupId)`: the id in the `D` format.
- `TryParseClassificationRights(key, out useCaseId, out userGroupId, out classificationIdentifier)` and
  `TryParseUserGroup(key, out userGroupId)` read them back, decoding every part; they return false for
  any other key and never throw. `EncodePart` and `DecodePart` encode and decode one part.

## Headers

CloudEvents 1.0, Kafka binary content mode, UTF-8, on every message including tombstones
(`AccessEventHeaders.Create(eventType, source, time, tombstone)`): `ce_specversion=1.0`, `ce_type`,
`ce_id` (a new GUID per message), `ce_source=core-access`, `ce_time` (RFC 3339, UTC) and
`content-type: application/json`, which a tombstone does not have.

## Bodies

JSON as `AccessEventJson.Options` writes it: PascalCase, null properties left out, `false` and `0`
written, GUIDs as lower-case strings with hyphens. At most 1 MiB (`AccessEventJson.MaxMessageBytes`).

### `ClassificationRightsUpserted`

The rights of one user group on the properties of one classification within one use case, in full: a
property without an entry has no right.

| Field | JSON | Required | Meaning |
|---|---|---|---|
| `UseCaseId` | string (GUID) | yes | The core-use-case id of the use case; the same as in the key. |
| `UserGroupId` | string (GUID) | yes | The Keycloak id of the user group; the same as in the key. A user's groups come from the `groups` claim of their token (see the user groups). |
| `ClassificationIdentifier` | string | yes | The identifier of the classification as on the guideline topic (`Gaeco.Guideline.Contracts`); the same as in the key. Not scoped to a guideline: the rights apply to every classification with this identifier. |
| `Properties` | array of `PropertyRightContent` | yes | The rights, ordered by `PropertyIdentifier`. core-access writes at least one. |

`PropertyRightContent`:

| Field | JSON | Required | Meaning |
|---|---|---|---|
| `PropertyIdentifier` | string | yes | The identifier of the property: the `Identifier` of the `Property` of a classification property on the guideline topic. |
| `Right` | string | yes | `Read` or `Write` (`AccessRights`); `Write` includes `Read`. Another value belongs to a newer contract version and counts as no right. |

Only rights on a use case, classification property and user group core-access knows are on the
topic; when one of them is gone, the key gets a tombstone or an upsert without the property.

```json
{
  "UseCaseId": "6f1c2a4e-0d3b-4c55-9a51-1b2c3d4e5f60",
  "UserGroupId": "0b7e9c1d-2f3a-4b5c-8d6e-7f8091a2b3c4",
  "ClassificationIdentifier": "IfcWall",
  "Properties": [
    { "PropertyIdentifier": "Pset_WallCommon.FireRating", "Right": "Write" },
    { "PropertyIdentifier": "Pset_WallCommon.IsExternal", "Right": "Read" }
  ]
}
```

### `UserGroupUpserted`

A Keycloak user group, so a reader can map the `groups` claim of a token (the group paths, e.g.
`/Planners`) to the ids the rights use.

| Field | JSON | Required | Meaning |
|---|---|---|---|
| `UserGroupId` | string (GUID) | yes | The Keycloak id of the group; the same as in the key. |
| `Name` | string | yes | The name of the group. |
| `Path` | string | yes | The full path, e.g. `/Planners`, as the `groups` claim carries it; never empty. |

```json
{ "UserGroupId": "0b7e9c1d-2f3a-4b5c-8d6e-7f8091a2b3c4", "Name": "Planners", "Path": "/Planners" }
```

### Tombstones

`ClassificationRightsDeleted` and `UserGroupDeleted` have no body; the ids are in the key. A group
gone from Keycloak gets a tombstone on the user group topic, and its rights get theirs on the rights
topic, in another transaction.

## Reader rules

- Read with `isolation.level=read_committed`. Once you have caught up (partition EOF), you hold every
  action you have seen in full.
- The type comes first: skip quietly a message whose value is not null and whose `ce_type` is no
  upsert type of this version, and a tombstone whose key is a key of neither topic. Both belong to a
  newer contract version.
- A null value is a tombstone, whatever its `ce_type`: delete the key. The two topics have keys of
  different shapes, so the key tells which.
- The key is the identity: a body takes a missing id from its key; a body that names other ids, or an
  upsert whose key is no key of its topic, is skipped and logged as an error.
- A property entry without a `PropertyIdentifier`, or with a `Right` other than `Read` or `Write`,
  counts as no right. A property listed more than once keeps its strongest right. An upsert left with
  no right is the same as a tombstone of its key.
- A user's right on a property is the strongest right of any of their groups
  (`AccessRights.Strongest`). A claim starting with `/` is a path; a reader takes the path as name if
  `Name` is empty.
- Every message stands on its own: there is no order between keys and no relation between the topics.
- Ignore unknown headers and unknown body properties. Skip a message that cannot be decoded, and only
  that message.

## In .NET

| Type | Holds |
|---|---|
| `AccessTopics` | `ClassificationRights`, `UserGroups`, `Partitions`, `Configs` (read-only) |
| `AccessEventTypes` | the four types, `IsKnown(type)` |
| `AccessEventKeys` | `ClassificationRights(...)`, `UserGroup(id)`, `TryParseClassificationRights`, `TryParseUserGroup`, `EncodePart`, `DecodePart` |
| `AccessEventHeaders` | the header names and values, `Create(type, source, time, tombstone = false)` |
| `AccessEventJson` | `Options`, `MaxMessageBytes`, `Serialize`, `SerializeToUtf8Bytes`, `Deserialize<T>`, `Read(key, type, value)` |
| `AccessEvent` | the four events; each has `Topic` and `ToKey()` |
| `AccessRights` | `Read`, `Write`, `IsKnown(right)`, `Strongest(first, second)` |

`AccessEventJson.Read` applies the rules of the type and the key: it returns null for a message to
skip quietly, and throws `FormatException` (no key; an upsert with a key that is no key of its topic;
a body that names other ids) or `JsonException` (no JSON of the type) for a malformed one. Check that
the event's `Topic` is the topic the message came from.

```csharp
// message: a Confluent.Kafka Message<string, byte[]?> of either topic.
var type = message.Headers?.TryGetLastBytes(AccessEventHeaders.Type, out var t) == true ? Encoding.UTF8.GetString(t) : null;
switch (AccessEventJson.Read(message.Key, type, message.Value))   // throws for a malformed message
{
    case ClassificationRightsUpserted rights: /* replace the rights of the key */ break;
    case ClassificationRightsDeleted rights: /* delete the rights of the key */ break;
    case UserGroupUpserted group: /* replace the group */ break;
    case UserGroupDeleted group: /* delete the group */ break;
    case null: /* a newer contract version: skip */ break;
}

// Writing, as core-access does.
var group = new UserGroupUpserted { UserGroupId = id, Name = "Planners", Path = "/Planners" };
var headers = new Headers();
foreach (var (name, value) in AccessEventHeaders.Create(AccessEventTypes.UserGroupUpserted, "core-access", DateTimeOffset.UtcNow))
    headers.Add(name, Encoding.UTF8.GetBytes(value));
producer.Produce(group.Topic, new Message<string, byte[]?> { Key = group.ToKey(), Value = AccessEventJson.SerializeToUtf8Bytes(group), Headers = headers });
```
