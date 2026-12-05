using System.Data;
using System.Data.SqlClient;
using EMS.DAL.ADO.NET.Entities;
using EMS.DAL.ADO.NET.Repositories;
using EMS.DAL.ADO.NET.Repositories.Contracts;
using EventCatalogApi.Protos;
using Npgsql;
using RegistrationService.Services;
using ServiceDefaults;

AppContext.SetSwitch("System.Net.Http.SocketsHttpHandler.Http2UnencryptedSupport", true);

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.

builder.Services.AddControllers().ConfigureApiBehaviorOptions(options =>
{
    var createResponse = options.InvalidModelStateResponseFactory;
    options.InvalidModelStateResponseFactory = context =>
    {
        foreach (var (path, entry) in context.ModelState.Where(pair => pair.Key.StartsWith("$.", StringComparison.Ordinal)).ToArray())
        {
            if (entry is null)
                continue;

            var field = path[2..].ToLowerInvariant();
            foreach (var error in entry.Errors)
                context.ModelState.TryAddModelError(field, string.IsNullOrEmpty(error.ErrorMessage) ? "Enter a valid value." : error.ErrorMessage);
            context.ModelState.Remove(path);
        }

        return createResponse(context);
    };
});
// Learn more about configuring Swagger/OpenAPI at https://aka.ms/aspnetcore/swashbuckle
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

builder.Services.AddScoped<IDbConnection>(s =>
{
    var conn = new NpgsqlConnection(builder.Configuration.GetConnectionString("VenueDb"));
    conn.Open();
    return conn;
});

builder.Services.AddScoped<IDbTransaction>(s =>
{
    var conn = s.GetRequiredService<IDbConnection>();
    return conn.BeginTransaction();
});

// Service Defaults
builder.AddServiceDefaults();

// Keycloak JWT auth
builder.Services.AddKeycloakJwtAuth(builder.Configuration);
builder.Services.AddAuthorizationBuilder();

builder.Services.AddScoped<IVenueRepository, VenueRepository>();
builder.Services.AddScoped<IEventRepository, EventRepository>();
builder.Services.AddScoped<IUserRepository, UserRepository>();
builder.Services.AddScoped<IUOW, UOW>();

builder.Services.AddGrpcClient<EventCatalog.EventCatalogClient>(options =>
    options.Address = new Uri(builder.Configuration["services:EventCatalogService:grpc:0"]
        ?? builder.Configuration["services:EventCatalogService:http:0"]
        ?? "http://EventCatalogService"));
builder.Services.AddScoped<IUpcomingEventsChecker, GrpcUpcomingEventsChecker>();

var app = builder.Build();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.Run();

public partial class Program { }
