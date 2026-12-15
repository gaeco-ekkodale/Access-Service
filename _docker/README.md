# Access Rights

Decides which classes and properties of a guideline a group may see and change, per use case.
Every module reads the rights from the events Access publishes.

- **access-server**: the API, reached through Traefik at `ACCESS_SERVER_HOSTNAME`.
- **access-client**: the App *Access Rights* in the menu, mounted at `MOUNT_ROUTE`.
- **access-postgres**: PostgreSQL for rules, groups, the publishing state and the Kafka read positions.

Needs at least one published guideline, one use case and the groups from Keycloak. Only users with
the role `admin` of the client `core-access` may change rights; everyone else sees them read-only.

User guide and developer docs: `docs/` in the repository.
