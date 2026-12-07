using Aspire.Hosting.ApplicationModel;

var builder = DistributedApplication.CreateBuilder(args);

var userPostgresPassword = builder.AddParameter("PostgresPassword", secret: true);
var keycloakAdminPassword = builder.AddParameter("KeycloakAdminPassword", secret: true);

// a blank value would become the ems-admin secret on realm import and any caller could sign in
if (builder.Configuration["Parameters:EmsAdminClientSecret"] is { } emsAdminSecretValue
    && string.IsNullOrWhiteSpace(emsAdminSecretValue))
{
    throw new InvalidOperationException("Parameters:EmsAdminClientSecret must not be blank");
}

var emsAdminClientSecret = builder.AddParameter("EmsAdminClientSecret", secret: true);

//DBs
var mongo = builder.AddMongoDB("mongo")
    .WithDataVolume()
    .WithSingleNodeReplicaSet()
    .AddDatabase("EventCatalogDb");

var postgres = builder.AddPostgres("postgres", password: userPostgresPassword)
    .WithDataVolume("postgres-volume")
    .WithPgAdmin();

var venueDb = postgres.AddDatabase("VenueDb");
var userProfileDb = postgres.AddDatabase("UserProfileDb");
var keycloakDb = postgres.AddDatabase("KeycloakDb");

var redis = builder.AddRedis("Redis")
    .WithDataVolume();

var rabbitmq = builder.AddRabbitMQ("rabbitmq")
    .WithManagementPlugin();

// Keycloak IdP — LOCAL-ONLY: start-dev mode
var keycloak = builder.AddContainer("keycloak", "quay.io/keycloak/keycloak", "26.0")
    .WithHttpEndpoint(port: 8180, targetPort: 8080, name: "http")
    .WithEnvironment("KC_DB", "postgres")
    .WithEnvironment("KC_DB_URL", $"jdbc:postgresql://postgres:5432/KeycloakDb")
    .WithEnvironment("KC_DB_USERNAME", "postgres")
    .WithEnvironment("KC_DB_PASSWORD", userPostgresPassword)
    .WithEnvironment("KC_BOOTSTRAP_ADMIN_USERNAME", "admin")
    .WithEnvironment("KC_BOOTSTRAP_ADMIN_PASSWORD", keycloakAdminPassword)
    .WithEnvironment("EMS_ADMIN_CLIENT_SECRET", emsAdminClientSecret)
    .WithEnvironment("KC_HEALTH_ENABLED", "true")
    // LOCAL-ONLY: disable theme caching so edits to ../keycloak/themes show up
    // on the next page load without restarting the container.
    .WithEnvironment("KC_SPI_THEME_CACHE_THEMES", "false")
    .WithEnvironment("KC_SPI_THEME_STATIC_MAX_AGE", "-1")
    .WithBindMount("../keycloak/realm-ems.json", "/opt/keycloak/data/import/realm-ems.json")
    .WithBindMount("../keycloak/themes", "/opt/keycloak/themes")
    .WithArgs("start-dev", "--import-realm")
    .WaitFor(postgres);

var keycloakAuthority = "http://localhost:8180/realms/ems";

//Services
var eventCatalog = builder.AddProject<Projects.EventCatalogApi>("EventCatalogService")
    //.WithReplicas(3)
    .WithReference(mongo)
    // without a direct connection the driver would try the address the member has inside its container
    .WithEnvironment("ConnectionStrings__EventCatalogDb",
        ReferenceExpression.Create($"{mongo.Resource.ConnectionStringExpression}&directConnection=true"))
    .WithReference(redis)
    .WithReference(rabbitmq)
    .WithEnvironment("Keycloak__Authority", keycloakAuthority)
    .WithEnvironment("Keycloak__Audience", "ems-api")
    .WithEnvironment("Keycloak__RequireHttpsMetadata", "false")
    .WaitFor(mongo)
    .WaitFor(redis)
    .WaitFor(rabbitmq);

if (builder.ExecutionContext.IsRunMode)
{
    eventCatalog.WithHttpEndpoint(name: "grpc")
        .WithEndpoint("grpc", endpoint => endpoint.Transport = "http2")
        .WithEnvironment("Kestrel__Endpoints__grpc__Protocols", "Http2")
        .WithEnvironment(context =>
        {
            foreach (var endpoint in eventCatalog.Resource.GetEndpoints())
            {
                context.EnvironmentVariables[$"Kestrel__Endpoints__{endpoint.EndpointName}__Url"] =
                    ReferenceExpression.Create($"{endpoint.Property(EndpointProperty.Scheme)}://localhost:{endpoint.Property(EndpointProperty.TargetPort)}");
            }
        });
}

var userProfile = builder.AddProject<Projects.UserProfileServiceAPI>("UserProfileService")
    //.WithReplicas(3)
    .WithReference(redis)
    .WithReference(userProfileDb)
    .WithReference(rabbitmq)
    .WithEnvironment("Keycloak__Authority", keycloakAuthority)
    .WithEnvironment("Keycloak__Audience", "ems-api")
    .WithEnvironment("Keycloak__RequireHttpsMetadata", "false")
    .WithEnvironment("Keycloak__AdminClientSecret", emsAdminClientSecret)
    .WaitFor(postgres)
    .WaitFor(redis)
    .WaitFor(rabbitmq);

var venue = builder.AddProject<Projects.VenueService>("VenueService")
    //.WithReplicas(3)
    .WithReference(redis)
    .WithReference(venueDb)
    .WithReference(eventCatalog)
    .WithEnvironment("Keycloak__Authority", keycloakAuthority)
    .WithEnvironment("Keycloak__Audience", "ems-api")
    .WithEnvironment("Keycloak__RequireHttpsMetadata", "false")
    .WaitFor(postgres)
    .WaitFor(redis);

//Detox
builder.AddDockerfile("detox", "../Services/DetoxService")
    .WithBindMount("../models/toxicity-v1", "/models/toxicity-v1", isReadOnly: true)
    .WithEnvironment("MODEL_DIR", "/models/toxicity-v1")
    .WithEnvironment("MODEL_VERSION", "toxicity-v1")
    .WithEnvironment("RABBITMQ_URL", rabbitmq.Resource.ConnectionStringExpression)
    .WithEnvironment("PREFETCH_COUNT", "16")
    .WithEnvironment("TORCH_NUM_THREADS", "2")
    .WithHttpEndpoint(port: 8084, targetPort: 8000, name: "http")
    .WithHttpHealthCheck("/health")
    .WaitFor(rabbitmq);

//Aggregator
var aggregator = builder.AddProject<Projects.Aggregator>("Aggregator")
    .WithReference(redis)
    .WithReference(venue)
    .WithReference(eventCatalog)
    .WithReference(userProfile)
    .WithEnvironment("Keycloak__Authority", keycloakAuthority)
    .WithEnvironment("Keycloak__Audience", "ems-api")
    .WithEnvironment("Keycloak__RequireHttpsMetadata", "false")
    .WaitFor(venue)
    .WaitFor(userProfile)
    .WaitFor(eventCatalog)
    .WaitFor(redis);

//Api Gateway
var gateway = builder.AddProject<Projects.ApiGateway>("ApiGateway")
    .WithHttpEndpoint(port: 5000, name: "gateway") //htpp issue
    .WithReference(eventCatalog)
    .WithReference(venue)
    .WithReference(userProfile)
    .WithReference(aggregator)
    .WithEnvironment("Keycloak__Authority", keycloakAuthority)
    .WithEnvironment("Keycloak__Audience", "ems-api")
    .WithEnvironment("Keycloak__RequireHttpsMetadata", "false")
    .WaitFor(eventCatalog)
    .WaitFor(venue)
    .WaitFor(userProfile)
    .WaitFor(aggregator);


builder.Build().Run();
