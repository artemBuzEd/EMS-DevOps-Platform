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

## ⚠️ Troubleshooting on Mac (M1/M2/M3)
If you see performance warnings, ensure you are **not** forcing `platform: linux/amd64` in docker-compose. I am doing this because while building images, I get an error due to arm64. You can try removing `platform: linux/amd64`. As soon as I find a solution to this problem, I will update the docker-compose file. The .NET images support Apple Silicon natively, so try it on your machine.