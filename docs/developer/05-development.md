# Development

## Running from the IDE

```bash
dotnet run --project Server/Api       # http://localhost:5131, appsettings.Development.json
```

It needs PostgreSQL on `localhost:5433` (start `access-postgres` from the compose files) and
Kafka and Keycloak of the local gaeco stack.

```bash
cd Client
cp .env.example .env
npm ci
npm run dev                            # http://localhost:3000, StandaloneApp.tsx plays the PluginHost
```

Standalone the client logs in itself with `VITE_KEYCLOAK_CLIENT_ID`; that client must exist in the
realm and carry the `admin` role for editing. `npm run generate-client-local` regenerates
`src/api/AccessService` from the running server's OpenAPI document.

## Tests

```bash
dotnet test Gaeco.Access.sln
cd Client && npm run lint && npm test && npm run build
```

The endpoint tests host the app in memory (FastEndpoints.Testing). `Server/Infrastructure.Tests`
and `Packages/Projection.Tests` start PostgreSQL and Kafka with Testcontainers, so Docker must be
running. The scale tests (`RulesAtScaleTests`, a guideline of IFC's size) run only with
`ACCESS_SCALE_TESTS=1`.

## Database migrations

EF Core with PostgreSQL; the API applies pending migrations on start. From the repository root, with
dotnet-ef 10.0.x:

```bash
dotnet dnx dotnet-ef@10.0.12 --yes -- migrations add AddSomething \
  --project ./Server/Infrastructure/Infrastructure.csproj --startup-project ./Server/Api/Api.csproj

dotnet dnx dotnet-ef@10.0.12 --yes -- migrations has-pending-model-changes \
  --project ./Server/Infrastructure/Infrastructure.csproj --startup-project ./Server/Api/Api.csproj
```

Use a PascalCase name and commit the migration with its `.Designer.cs` and the model snapshot.
