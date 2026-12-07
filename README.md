# EMS DevOps Platform


## 🚀 Getting Started

### Prerequisites
- Docker Desktop
- .NET 8 SDK (for local development)

### Running with Docker Compose
1. **Clone the repository:**
   ```bash
   git clone https://github.com/artemBuzEd/EMS-DevOps-Platform.git
   cd EMS-DevOps-Platform
   ```

2. **Start the services:**
   ```bash
   docker-compose up -d --build
   ```
   *Note: The `--build` flag ensures standard changes to code are recompiled into containers.*

3. **Verify Status:**
   ```bash
   docker-compose ps
   ```

### 🔧 Configuration
The project uses environment variables for configuration. See `docker-compose.yml` for default values.
- **Ports:**
    - Aggregator: `8083`
    - User Profile: `8080`
    - Event Catalog: `8081`
    - Venue: `8082`

## 🐳 DevOps Features
- **Optimized DockerImages**: Uses Multi-stage builds and Alpine Linux for small footprint (~100MB).
- **Security**: Containers run as non-root user (`USER app`).
- **Resilience**: Service startup is orchestrated using Docker Healthchecks (Apps wait for DBs to be healthy).

## 🍃 EventCatalog database (MongoDB replica set)

Deleting an event writes the event removal and an outgoing message in one transaction, and MongoDB has transactions only on a replica set. Compose and Aspire therefore run MongoDB as a single node replica set `rs0`:

- `mongo/start-replica-set.sh` writes a new key file (required because authentication is on) at every start, with mode `400` and owned by `mongodb`, then starts `mongod --replSet rs0`.
- The set is initiated once, by the health check. Compose uses `mongo/replica-set-health.js`, Aspire uses `AppHost/MongoReplicaSet.cs`. Both report healthy only when there is a primary.
- Clients connect with `directConnection=true`, because the member is registered under its name inside the container network (`mongo:27017` in Compose, `localhost:27017` under Aspire). Add it to your own tools too, for example `mongodb://<user>:<password>@localhost:24654/?authSource=admin&directConnection=true`.

**One time step for an existing local volume.** Nothing has to be deleted or migrated, and the data stays. The container only has to be recreated so that it picks up the new startup:
```bash
docker-compose up -d --build
docker-compose ps mongo   # healthy once the set has a primary
```
Under Aspire, stop the AppHost and start it again.

## 📨 Deleted events

Deleting an event also removes its comments and calendar entries. EventCatalog stores an `EventDeleted` message in its `outbox` collection in the same transaction as the delete, then publishes it. UserProfileService consumes it. Training samples and moderation results stay.

| exchange | routing key | queue | queue arguments |
|---|---|---|---|
| `events` (topic, durable) | `event.deleted` | `userprofile.event-deleted` | `x-queue-type: quorum`, `x-delivery-limit: -1` |

Both services declare all of it from `Common/Messaging/EventsTopology.cs`. There is no delivery limit, so a message waits out a database outage instead of being dropped.
```json
{"schema": 1, "message_id": "11111111-1111-1111-1111-111111111111", "event_id": "6500000000000000000000ab", "deleted_at": "2026-12-07T12:00:00Z", "correlation_id": "33333333-3333-3333-3333-333333333333"}
```

## 🗄️ UserProfileService database

The schema comes from EF Core migrations only (`Services/UserProfileService/DAL/Migrations`). On startup the service applies them, and if that fails it exits with the error. It never builds the schema from the model.

**Changing the model:** add a migration, then check nothing is pending. A unit test (`MigrationsTests`) fails when they drift apart.
```bash
dotnet tool install --global dotnet-ef --version 9.0.9   # once
cd Services/UserProfileService
dotnet ef migrations add <Name> --project DAL --startup-project UserProfileServiceAPI
dotnet ef migrations has-pending-model-changes --project DAL --startup-project UserProfileServiceAPI
```

**Resetting an older local database.** A database created before the baseline migration was introduced was built straight from the model and has no migration history (or has the old `v_1.x` history). The service then stops at startup with `relation "UserProfile" already exists`. Local data is demo data, so empty the UserProfile database and restart; the service recreates the schema and reseeds it. Only the UserProfile database is touched (venues and Keycloak live elsewhere).

Docker Compose (`POSTGRES_USER` and `POSTGRES_USER_DB` come from your `.env`):
```bash
docker-compose exec postgres psql -U "$POSTGRES_USER" -d "$POSTGRES_USER_DB" \
  -c 'DROP SCHEMA public CASCADE; CREATE SCHEMA public;'
docker-compose restart user-profile-service
```

Aspire (`AppHost`): find the Postgres container with `docker ps --filter name=postgres`, then
```bash
docker exec <container> psql -U postgres -d UserProfileDb \
  -c 'DROP SCHEMA public CASCADE; CREATE SCHEMA public;'
```
and restart the `UserProfileService` resource from the Aspire dashboard. Deleting the whole `postgres-volume` also works, but it wipes the Venue and Keycloak databases too.

## 🔐 UserProfileService: suspending users (Keycloak admin client)

Suspending a user disables them in Keycloak first and then records `is_suspended` in the profile. The service talks to the Keycloak admin API as the confidential client `ems-admin` (service account only, no user logins). Its service account holds just the `realm-management` roles `view-users` and `manage-users`; never add `realm-admin` or `manage-realm`.

**Secret.** The client secret is not in the repo. Keycloak fills `${EMS_ADMIN_CLIENT_SECRET}` in `keycloak/realm-ems.json` from its environment when it imports the realm, and UserProfileService reads the same value from `Keycloak__AdminClientSecret`.
```bash
openssl rand -hex 32   # generate one
```
- Docker Compose: add `EMS_ADMIN_CLIENT_SECRET=<value>` to `.env`. Compose refuses to start while it is unset or empty.
- Aspire (`AppHost`): `dotnet user-secrets set "Parameters:EmsAdminClientSecret" "<value>" --project AppHost`

Never import the realm with the variable unset or empty. Keycloak accepts that silently, and the client secret becomes the literal text `${EMS_ADMIN_CLIENT_SECRET}` or an empty string, both of which then authenticate. If Keycloak ever started that way, regenerate the secret (Clients, `ems-admin`, Credentials, Regenerate) and put the new value in `.env` or user-secrets. Treat the secret like an admin password: `manage-users` can also reset passwords and assign realm roles, including `admin`.

**Existing dev realm.** `--import-realm` skips a realm that already exists, so a realm created before this change has no `ems-admin` client. Add it by hand in the Keycloak admin console (`http://localhost:8180`, realm `ems`), or delete the Keycloak data and let the import run again:
1. Clients, Create client. Client ID `ems-admin`, Next.
2. Turn Client authentication on. Turn Standard flow and Direct access grants off. Turn Service accounts roles on. Save.
3. Credentials tab: copy the Client secret into `EMS_ADMIN_CLIENT_SECRET` (`.env`) or the Aspire parameter above. Keycloak generates it; the console has no field to type your own.
4. Service accounts roles tab, Assign role, filter by clients, pick `realm-management`: `view-users` and `manage-users` only.
5. Restart UserProfileService, then check the secret works (expect `200`):
```bash
curl -s -o /dev/null -w '%{http_code}\n' \
  -d grant_type=client_credentials -d client_id=ems-admin \
  --data-urlencode "client_secret=$EMS_ADMIN_CLIENT_SECRET" \
  http://localhost:8180/realms/ems/protocol/openid-connect/token
```

**Behaviour to know.** A suspended user can't sign in or refresh a session. An access token that was already issued keeps working until it expires (up to 5 minutes); this is accepted. If Keycloak and the profile disagree (a failed save after Keycloak was updated, or a change made in the Keycloak console), use Resync on the Users page to copy Keycloak's `enabled` flag into the profile.

## 🧪 Detox service

`Services/DetoxService` runs the toxicity model (Python 3.12, FastAPI). It scores text over HTTP and from RabbitMQ and never decides what happens to a comment. No .NET service uses it yet.

**Model.** The weights are not in git or in any image. Put the model folder at `models/toxicity-v1/` in the repo root: `model.safetensors`, `config.json`, the tokenizer files, `inference_config.json`, `environment.json` and `golden.json`. It is mounted read-only at `/models/toxicity-v1`. The container runs as a non-root user, so on Linux the folder and files must be readable by others.

**`.env` keys.** Compose refuses to start while either is unset or empty. Use letters and digits only, because both go into a connection URL (`openssl rand -hex 24`).
```
RABBITMQ_USER=<value>
RABBITMQ_PASSWORD=<value>
```
RabbitMQ applies them only when its data volume is first created. Aspire needs no keys; it generates the password itself.

**Run.**
```bash
docker-compose up -d --build rabbitmq detox-service
docker-compose ps rabbitmq detox-service   # both healthy once the model is loaded
```
The RabbitMQ management UI is at `http://localhost:15672` (under Aspire, open it from the dashboard). Under both Compose and Aspire the detox service is on port `8084`, so don't run the two at once.

**Call it.** `/v1/predict` is internal: it has no authentication and is not routed through the API gateway.
```bash
curl -s http://localhost:8084/v1/predict \
  -H 'Content-Type: application/json' \
  -d '{"text": "That DJ set was sick! Best night ever."}'
```
`harmful` is the Toxicity Score, `P(hate) + P(offensive)`. Other endpoints: `/alive`, `/health` (503 until the model is warmed up and the broker is connected) and `/v1/model`. At startup the service warns when installed versions differ from the model's `environment.json`; the `torch` build suffix always differs, because training used CUDA and the service uses the CPU build.

**Queues.** The service declares these on startup. Anything else that declares them must use the same arguments.

| name | arguments | routing key on the `moderation` exchange (direct, durable) |
|---|---|---|
| `moderation.requests` | `x-queue-type: quorum`, `x-delivery-limit: 5`, `x-dead-letter-exchange: ""`, `x-dead-letter-routing-key: moderation.requests.dlq` | `request` |
| `moderation.results` | `x-queue-type: quorum` | `result` |
| `moderation.requests.dlq` | `x-queue-type: quorum` | none |

To try the queue by hand, publish this to the `moderation` exchange with routing key `request`, then read `moderation.results`:
```json
{"schema": 1, "message_id": "11111111-1111-1111-1111-111111111111", "moderation_attempt_id": "22222222-2222-2222-2222-222222222222", "comment_id": 1, "comment_version": 1, "text": "You're worthless", "requested_at": "2026-12-06T12:00:00Z", "correlation_id": "33333333-3333-3333-3333-333333333333"}
```

**Settings.** `MODEL_DIR`, `MODEL_VERSION`, `RABBITMQ_URL`, `PREFETCH_COUNT` (16), `TORCH_NUM_THREADS` (2). Logs are also exported over OTLP when `OTEL_EXPORTER_OTLP_ENDPOINT` is set.

**Tests.** From the repo root:
```bash
python3.12 -m venv Services/DetoxService/.venv
source Services/DetoxService/.venv/bin/activate
pip install torch==2.15.0 --index-url https://download.pytorch.org/whl/cpu
pip install -r Services/DetoxService/requirements-dev.txt

pytest Services/DetoxService                                    # no model needed
MODEL_DIR=models/toxicity-v1 pytest Services/DetoxService -s    # adds the golden and windowing tests
```

## ⚠️ Troubleshooting on Mac (M1/M2/M3)
If you see performance warnings, ensure you are **not** forcing `platform: linux/amd64` in docker-compose. I am doing this because while building images, I get an error due to arm64. You can try removing `platform: linux/amd64`. As soon as I find a solution to this problem, I will update the docker-compose file. The .NET images support Apple Silicon natively, so try it on your machine.