<div align="center">
  <img src="https://raw.githubusercontent.com/gaeco-ekkodale/.github/main/assets/gaeco_logo_horizontal_color.png" width="200" alt="gaeco logo">

  # core-access

  <em>Fine-grained access rights for classifications and their properties, resolved per use case and Keycloak user group.</em>

  [![License](https://img.shields.io/badge/license-fair--code-blue.svg)](LICENSE.md)
  [![Version](https://img.shields.io/github/v/release/gaeco-ekkodale/Access-Service)](../../releases)

  [gaeco-ekkodale Organization](https://github.com/gaeco-ekkodale) · [All Repos](https://github.com/orgs/gaeco-ekkodale/repositories)
</div>

---

gaeco (Graphs for Architecture, Engineering, Construction, Operations) is an event-driven microservice platform for BIM data management. It translates external building-industry standards (IFC, IBPDI, Brick Schema, ASHRAE 223 and others) into a shared, versioned classification and relationship model (Guideline + Ontology) and exposes consistent, graph-based building data (Instance) across use cases and departments — without forcing every consumer onto one rigid schema. Built for organizations managing building/portfolio data across disconnected departmental systems (construction, facilities management, leasing, accounting) that need automatic, reliable data propagation instead of manual, error-prone hand-offs.

> This project is licensed under the [Source Available](LICENSE.md). Source code is viewable and usable; commercial use is restricted.

---

## What it does

core-access decides which user group may read or write which property of which class, per use case.
Admins set the rights in the **Access Rights** app of the PluginHost as a few rules on a guideline,
a class or a property; the nearest rule wins. The server expands the rules into rights per property
and publishes them on Kafka, so other services, such as the event router and the apps, keep them in
their own database with the package `Gaeco.Access.Projection`. Guidelines and use cases arrive as
projections from [Guideline-Service](https://github.com/gaeco-ekkodale/Guideline-Service) and
[UseCase-Service](https://github.com/gaeco-ekkodale/UseCase-Service); the groups come from Keycloak.
How rights fit into gaeco: [user guide](https://github.com/gaeco-ekkodale/gaeco/tree/main/docs/user).

## Running it

core-access is part of the gaeco platform core and runs with it; see the
[quickstart](https://github.com/gaeco-ekkodale/gaeco).

## Develop locally

Needs Docker, the .NET 10 SDK, Node.js and the local gaeco stack (Keycloak, Kafka, core-guideline,
core-use-case, PluginHost).

```bash
cd _docker
cp .env.example .env
docker compose up -d --build     # docker-compose.yml + docker-compose.override.yml
```

The server image restores the `Gaeco.*` packages with the build secret `nugetconfig`
(`_docker/nuget.config`): copy `_docker/nuget.config.example` to
`_docker/nuget.config` and add a GitHub token with `read:packages`. Ports on `127.0.0.1`: API `5131`
(Swagger at `/swagger`), client `3132`, PostgreSQL `5433`. The PluginHost shows the client from the
labels `app.mfe.*` of `access-client`.

```bash
dotnet run --project Server/Api                    # appsettings.Development.json, http://localhost:5131
dotnet test Gaeco.Access.sln                       # Docker needed (Testcontainers)
cd Client && npm ci && npm run dev                 # standalone on http://localhost:3000
cd Client && npm run lint && npm test && npm run build
```

| Folder | What |
|---|---|
| `Server/Api`, `Server/Domain`, `Server/Infrastructure` | The server |
| `Client` | The Access Rights micro-frontend |
| `Packages/Contracts` | `Gaeco.Access.Contracts`: the Kafka contract ([README](Packages/Contracts/README.md)) |
| `Packages/Projection` | `Gaeco.Access.Projection`: the topics as tables for consumers ([README](Packages/Projection/README.md)) |
| `_docker` | Compose files, env schemas and the package manifest for the AppOrchestrator |

## Documentation

- User guide: the Access Rights app, page by page, in `docs/user/`, which is not part of the public
  repository; see the [gaeco user guide](https://github.com/gaeco-ekkodale/gaeco/tree/main/docs/user).
- [Developer docs](docs/developer/): [architecture](docs/developer/01-architecture.md),
  [interfaces](docs/developer/02-interfaces.md), [data model](docs/developer/03-data-model.md),
  [configuration](docs/developer/04-configuration.md), [development](docs/developer/05-development.md),
  [memory](docs/developer/06-memory.md)

## License

[Source Available](LICENSE.md)
