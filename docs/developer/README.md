# core-access for developers

core-access keeps the access rights of gaeco: per use case and Keycloak user group, which
properties of which classes may be read or written. Admins set them as a few rules in the Access
Rights UI; the server expands the rules into rights per property and publishes them on Kafka, one
message per use case, group and class. Other services keep them in their own database with
`Gaeco.Access.Projection`.

## Pages

1. [Architecture](01-architecture.md): parts, the publication of rights and user groups, the projection hooks
2. [Interfaces](02-interfaces.md): REST API, Kafka topics written and read, progress hub, packages
3. [Data model](03-data-model.md): rules and their expansion, orphaned rules and rights, tables
4. [Configuration](04-configuration.md): server and client settings
5. [Development](05-development.md): running from the IDE, tests, database migrations
6. [Memory](06-memory.md): runtime settings and what the service holds in memory
