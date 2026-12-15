# Interfaces

## API

All under `api/`; Swagger UI at `/swagger`, health at `/health`. Every endpoint needs an
authenticated user except `/hubs/progress`. **Admin** is the policy `Admin`: the token's
`resource_access.core-access.roles` contains `admin` (the role the package declares with
`app.client.role.admin`); otherwise 403.

| Endpoint | Who | What |
|---|---|---|
| `GET AccessRules/usecase/{useCaseId}` | authenticated | The rules of every group of the use case, with `isOrphaned` |
| `GET AccessRules/usecases` | authenticated | The use cases that have rules |
| `PATCH AccessRules/usecase/{useCaseId}/usergroup/{userGroupId}` | admin | `{ changes: [{ guidelineId, classificationId?, propertyId?, right? }] }`; `right: null` removes a rule. At most 1,100 changes; answers `added`, `changed`, `removed` |
| `GET AccessRights[…]` | authenticated | The expanded rows: all, by id, use case, group, pair, class; each with `orphanReason` |
| `GET AccessRights/usecase/{u}/usergroup/{g}/export` | authenticated | Rules file of a pair |
| `POST AccessRights/usecase/{u}/usergroup/{g}/import` | admin | Import a rules file (`Replace` or `Merge`) |
| `DELETE AccessRights/orphaned?useCaseId=&userGroupId=` | admin | Delete orphaned rows of a pair, or of all pairs |
| `GET Guidelines`, `GET Guidelines/{id}/classes` | authenticated | Guidelines; the class tree (`id`, `name`, `code`, `parent`) |
| `GET Guidelines/{id}/classes/properties?classificationId=` | authenticated | The properties of a class with their property set |
| `GET Guidelines/search?text=&max=` | authenticated | Class properties by name or code, at most 2,000 |
| `GET Guidelines/{id}/classifications[…]`, `GET Classifications[…]` | authenticated | Classifications and their properties |
| `GET UseCases` | authenticated | The projected use cases |
| `GET UserGroups`, `GET UserGroups/user/{userId}` | authenticated | Keycloak groups |

JSON responses are compressed; the class list of IFC is about 330 KB uncompressed.

The export and import file format is described in [Data model](03-data-model.md#rules-and-rights).

## Kafka

### Published

| Topic | Key | Events |
|---|---|---|
| `ekkodale.gaeco.core-access.public.classificationrights` | `<useCaseId>/<userGroupId>/<classification>` | `ClassificationRightsUpserted` with the `Read`/`Write` rights on the class's properties; tombstone `ClassificationRightsDeleted` when the group has no right left on it |
| `ekkodale.gaeco.core-access.public.usergroups` | group id | `UserGroupUpserted` (id, name, path); tombstone `UserGroupDeleted` |

Both are compacted, one partition, `delete.retention.ms` 7 days, `segment.ms` and
`max.compaction.lag.ms` 1 hour, CloudEvents headers with `ce_source` `core-access`. The user groups let
consumers map the `groups` claim of a token (paths) to the ids the rights use. A full IFC grant for
one group is about 1,400 messages. How they are written: [Architecture](01-architecture.md#publication).

### Consumed

| Topic | Package | Tables |
|---|---|---|
| `ekkodale.gaeco.core-guideline.public.guidelines` | `Gaeco.Guideline.Projection` | `guideline_*` (prefix `guideline_`) |
| `ekkodale.gaeco.core-use-case.public.usecases` | `Gaeco.UseCase.Projection` | `usecase_*` (prefix `usecase_`) |

Each batch is applied in one database transaction with its read position (`*_checkpoint`) and the
hooks ([Architecture](01-architecture.md#projection-hooks)); a topic that no longer fits the checkpoint
is rebuilt by mark and sweep. Besides the package's keys, `AccessRightDbContext` adds two indexes on
`guideline_classification_property`.

## Progress hub

SignalR hub `/hubs/progress`, message `ProgressChanged`, one entry per stream: `guidelines` and
`useCases` consumed, `rights` published. Fields: `source`, `pending`, `applied`, `subjectId`
(`useCaseId/userGroupId` for `rights`), `retrying`, `rereading`, and `batchOpen`/`batchEvents` while a
rights transaction is open. The client shows them in its progress snackbar (`features/progress`,
`ConsumptionProgressSnackbar`) and refetches what a finished stream changed.

## Packages

| Package | What |
|---|---|
| `Gaeco.Access.Contracts` | Topics, events, headers, JSON ([README](../../Packages/Contracts/README.md)) |
| `Gaeco.Access.Projection` | The topics as tables in a consumer's database ([README](../../Packages/Projection/README.md)) |
