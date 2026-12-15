# Configuration

## Server

The server reads `appsettings*.json` and environment variables (`__` for `:`).
`_docker/docker-compose.yml` sets them from the `.env` variables; `_docker/.env.schema.yaml` is the
schema the AppOrchestrator fills.

| Setting | `.env` variable | What |
|---|---|---|
| `KEYCLOAK_CLIENT_ID` | fixed `core-access` | The client of server and UI: audience of the API, admin role, Kafka login, Keycloak groups |
| `KEYCLOAK_CLIENT_SECRET` | `KEYCLOAK_CLIENT_SECRET` | Its secret; label `app.client.secret`, the platform creates the client with it |
| `Keycloak__ServerUrl`, `Keycloak__Realm` | `KEYCLOAK_SERVER_HOSTNAME`, `KEYCLOAK_REALM` | Token issuer and the realm the groups are read from |
| `Kafka__Address` | `KAFKA_ADDRESS` | The broker |
| `Kafka__TokenEndpoint` | `KEYCLOAK_URL`, `KEYCLOAK_REALM` | Token endpoint for the Kafka login (inside the Docker network) |
| `Postgres__Host`, `__Port`, `__User`, `__Password`, `__Database` | `ACCESS_POSTGRES_PASSWORD` | The database |
| `OpenTelemetry__OtlpEndpoint` | `OTLP_ENDPOINT` | OTLP collector |

The server does not start without `KEYCLOAK_CLIENT_ID` and `KEYCLOAK_CLIENT_SECRET`. Topics,
consumer groups and tuning values are fixed in code.

## Client

`VITE_*` variables; in the image `docker-entrypoint.sh` replaces placeholders at container start.

| Variable | What |
|---|---|
| `VITE_ACCESS_SERVICE_API_URL` | The server (`https://${ACCESS_SERVER_HOSTNAME}`) |
| `VITE_KEYCLOAK_CLIENT_ID` | The client whose `admin` role allows editing (`core-access`) |
| `VITE_MOUNT_PATH` | The route in the PluginHost (`MOUNT_ROUTE`) |
| `VITE_KEYCLOAK_AUTHORITY` | Standalone only: the realm to log in to |

## Labels

The PluginHost shows the client from the labels `app.mfe.*` of `access-client`. The package declares
the role `admin` with `app.client.role.admin` and the client secret with `app.client.secret`.
