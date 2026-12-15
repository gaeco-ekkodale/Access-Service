# Architecture

core-access keeps the access rights of gaeco: per use case and Keycloak user group, which
properties of which classes may be read or written. Admins set them as a few rules in the Access
Rights UI; the server expands the rules into rights per property and publishes them on Kafka, one
message per use case, group and class. Other services keep them in their own database with
`Gaeco.Access.Projection`. Guidelines and use cases come in over Kafka as projections; the groups
come from Keycloak.

## Parts

| Path | What |
|---|---|
| `Server/Api` | ASP.NET Core with FastEndpoints: endpoints (`Endpoints/`), rules, publication (`Services/Publishing/`, `Producer/`), projection hooks, user group sync, use case cleanup, progress hub (`Hubs/`) |
| `Server/Domain` | Models (`AccessRule`, `AccessRight`, `UserGroup`, publication state) and repository interfaces |
| `Server/Infrastructure` | EF Core `AccessRightDbContext`, migrations, repositories, the rule SQL (`AccessRuleSql`) |
| `Packages/Contracts` | `Gaeco.Access.Contracts`: topics, events, headers, JSON ([README](../../Packages/Contracts/README.md)) |
| `Packages/Projection` | `Gaeco.Access.Projection`: the topics as tables in a consumer's database ([README](../../Packages/Projection/README.md)) |
| `Client` | React micro-frontend (Vite, Module Federation, MUI, Tailwind, TanStack Query), exposed as `./App` to the PluginHost |

## Publication

The topics and their events are in [Interfaces](02-interfaces.md#kafka).

**Requests.** Every change (saving or importing rules, deleting orphaned rows, the projection hooks,
the user group sync) writes a `rights_publication_request` row for the affected pair in the same
transaction.

**Publishing.** `AccessRightsPublicationHostedService` handles the open requests at start, right
after a change (`AccessRightsPublicationSignal`) and whenever a projection reports it caught up;
otherwise it waits, so an idle service sends no query. `AccessRightsPublisher` handles all pairs of
a call in one Kafka transaction (`transactional.id` `core-access.rights`, `acks=all`, zstd, up to 64
messages in flight): per pair it expands the rules, reads the active rights 100 classes at a time,
compares each class's message hash with `classification_rights_publication` and sends only the
changed classes, plus tombstones. Only after the commit are the hashes recorded and the requests
deleted, up to the highest id the call saw. A failed pair keeps its requests and is retried after
10 s, doubling up to 10 min. Only **active** rights are published: the use case projection holds the
use case, a guideline holds the class with the property, and Keycloak still has the group.

**Gate.** Rights are published only once both projections (guidelines, use cases) have caught up at
least once since start, and never while either rebuilds (`PublicationGate`), so a fresh instance
does not delete rights on the topic whose use case or class has not arrived yet.

**One writer, topic check, republish.** Each topic is written under a PostgreSQL advisory lock and a
fixed `transactional.id`; the topic is created and its settings corrected in code. `topic_position`
records its id and end after the last commit. The first cycle after start or a failure compares
them; while running, every acknowledged offset must be the next one. When they disagree the topic
is read back (`read_committed`), the hashes become the publication state and every pair is
requested again, so the diff sends what differs and tombstones what the database lacks, in one
transaction.

**User groups.** `UserGroupsSyncHostedService` mirrors the Keycloak groups into `usergroup` at start
and every hour (retry after 10 s, doubling up to 5 min), with the server's service account. A group
Keycloak no longer has is marked missing (`missing_since`): no longer listed or published, its rights
kept as orphaned until it returns with the same id. `UserGroupsPublisher` publishes them like the
rights (`transactional.id` `core-access.usergroups`, `user_group_publication`).

## Projection hooks

The guidelines and use cases arrive as projections ([Interfaces](02-interfaces.md#consumed)).

- `GuidelineProjectionRightsHandler` requests, per changed classification or deleted guideline, the
  publication of every pair with rules on the guideline or rows on the class. New classes follow
  their parent once the publication expands the rules again.
- `UseCaseProjectionRightsHandler` requests the publication for a new or deleted use case. On a
  deletion it removes the use case's rules and records it in `use_case_cleanup`;
  `UseCaseCleanupHostedService` then deletes its rows in chunks of 5,000. Use cases with rules the
  projection does not know count as deleted after 5 minutes while the projection is caught up. A use
  case created again starts without rules.

Lookups by classification identifier assume identifiers do not repeat across guidelines; if one does,
the guideline with the smallest id answers.
