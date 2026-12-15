# Data model

## Rules and rights

The rights of a group in a use case are kept as **rules** (`access_rule`), keyed by use case, group,
guideline, class identifier and property identifier:

| Kind | Target | Holds for |
|---|---|---|
| `Guideline` | the guideline | every class without a nearer rule, also classes that arrive later |
| `Class` | a class | the class and every class below it (`Parent` in the guideline), unless a lower class has its own rule |
| `Property` | a property of a class | that property of that class; wins over the class |

The **nearest rule wins**; without any rule the right is `None`. Rights are `None`, `Read` and
`Write`. There are no property set rules: *Set all* in the client stages one property rule per
property. At most 500 class and property rules per group and guideline (`AccessRuleLimits.Max`).

**Expansion.** The rules are expanded into the `accessright` rows (use case, group, class, property,
right; `None` is no row), which the publication sends. `AccessRulesRepository.ExpandAsync` does it
set-based in SQL (`AccessRuleSql`): a recursive CTE over `guideline_classification.parent` gives every
class its effective right, then one `UPDATE`, `DELETE` and `INSERT` against the pair's rows.
Identifiers are compared in byte order (`COLLATE "C"`); the statements run with `work_mem` of 128 MB
for their transaction. A class held by several guidelines takes the rules of the one with the
smallest id. A pair without any rule is not expanded. The publication expands a pair right before it
sends it, so a save, an import and a changed guideline all take the same path.

**Copying** the rules of another group happens in the client and is staged like any change.

**Export and import.** `GET …/export` returns a pair's rules as a file (`format:
gaeco.access-rights`, `version: 2`) with names for the reader, without use case and group, orphaned
rules left out. `POST …/import?mode=Replace|Merge` takes such a file; rules on targets the projection
does not hold are skipped and counted. A `version: 1` file (rights per property) is turned into rules
by `AccessRuleSql.DeriveFromRuleSource`: a class rule where most properties of a class differ from
what it inherits, a property rule where a property differs from its class.

## Orphaned rules and rights

A **rule** is orphaned while the guideline projection lacks its guideline, class or property. It is
kept, marked `isOrphaned`, gives no rows and applies again once its target returns; the client
offers to remove it. A **row** is orphaned while Keycloak lacks its group, the use case projection its
use case, or no class with its identifier has its property (`orphanReason`: `UserGroupMissing`,
`UseCaseMissing`, `ClassificationMissing`, `PropertyMissing`). Orphaned rows are not published.

## Tables

PostgreSQL, database `accessdb`. The API applies pending migrations on start.

| Table | What |
|---|---|
| `access_rule` | The rules: use case, group, guideline, kind, class, property, right |
| `accessright` | The expanded rights per property; written only by the expansion |
| `usergroup` | Keycloak groups: id, name, path, `missing_since` |
| `rights_publication_request` | Pairs to publish, written with each change |
| `classification_rights_publication` | Hash of the last message per use case, group and class on the topic |
| `user_group_publication` | Hash of the last message per group on the topic |
| `topic_position` | Topic id and end after the last commit, per topic |
| `use_case_cleanup` | Use cases whose rules and rights are removed in the background |
| `kafka_dead_letter` | Part of the schema, unused |
| `guideline_*`, `usecase_*` | The projections, written only by their packages |
