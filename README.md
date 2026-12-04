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

## ⚠️ Troubleshooting on Mac (M1/M2/M3)
If you see performance warnings, ensure you are **not** forcing `platform: linux/amd64` in docker-compose. I am doing this because while building images, I get an error due to arm64. You can try removing `platform: linux/amd64`. As soon as I find a solution to this problem, I will update the docker-compose file. The .NET images support Apple Silicon natively, so try it on your machine.