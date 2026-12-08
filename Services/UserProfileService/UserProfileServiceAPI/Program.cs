using BLL.DTOs.Request.ModerationPolicy;
using BLL.DTOs.Request.UserComment;
using BLL.DTOs.Request.UserEventCalendar;
using BLL.DTOs.Request.UserProfile;
using BLL.DTOs.Validation;
using BLL.DTOs.Validation.CreateValidation;
using BLL.DTOs.Validation.UpdateValidation;
using BLL.Mapping;
using BLL.Services;
using BLL.Services.Contracts;
using Common.FileStorage;
using Mapster;
using DAL.BogusSeed;
using DAL.BogusSeed.Fakers;
using DAL.EntityConfig;
using DAL.Repositories;
using DAL.Repositories.Contracts;
using DAL.UoW;
using FluentValidation;
using FluentValidation.AspNetCore;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using ServiceDefaults;
using WebApplication1.GrpcService;
using WebApplication1.Keycloak;
using WebApplication1.Messaging;
using WebApplication1.Middleware;

AppContext.SetSwitch("System.Net.Http.SocketsHttpHandler.Http2UnencryptedSupport", true);

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
if (builder.Environment.EnvironmentName == "Testing") 
{
    builder.Services.AddDbContext<UserProfileDbContext>(options =>
        options.UseSqlite("DataSource=:memory:"));
}
else 
{ 
    builder.Services.AddDbContext<UserProfileDbContext>(options => 
    {
        string connectionString = builder.Configuration.GetConnectionString("UserProfileDb");
        options.UseNpgsql(connectionString);
    });
}

// Mapster: apply IRegister mappings from the BLL assembly into the global config
// that the static .Adapt<>() calls use (bridges UserEventCalendar.user -> DTO.profile).
TypeAdapterConfig.GlobalSettings.Scan(typeof(UserEventCalendarMappingRegister).Assembly);

// ServiceDefaults
builder.AddServiceDefaults();

// Keycloak JWT auth
builder.Services.AddKeycloakJwtAuth(builder.Configuration);
builder.Services.AddKeycloakAdminClient(builder.Configuration);

builder.WebHost.ConfigureKestrel(serverOptions =>
{
    serverOptions.ConfigureEndpointDefaults(listenOptions =>
    {
        listenOptions.Protocols = HttpProtocols.Http1AndHttp2;
    });
});

// Redis
builder.Services.AddStackExchangeRedisCache(options =>
{
    options.Configuration = builder.Configuration.GetConnectionString("Redis");
    options.InstanceName = "UserProfile";
});
builder.Services.AddScoped<ILogger<UserProfileService>, Logger<UserProfileService>>();
//gRPC
builder.Services.AddGrpc(options =>
{
    options.EnableDetailedErrors = true;
});

builder.Services.AddControllers();
// Learn more about configuring Swagger/OpenAPI at https://aka.ms/aspnetcore/swashbuckle
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddProblemDetails();
builder.Services.AddTransient<GlobalExceptionHandlingMiddleware>();
//Repositories
builder.Services.AddScoped<IUserCommentRepository, UserCommentRepository>();
builder.Services.AddScoped<IUserProfileRepository, UserProfileRepository>();
builder.Services.AddScoped<IUserEventCalendarRepository, UserEventCalendarRepository>();
builder.Services.AddScoped<ITrainingSampleRepository, TrainingSampleRepository>();
builder.Services.AddScoped<IModerationRepository, ModerationRepository>();
//UnitOfWork
builder.Services.AddScoped<IUnitOfWork, UnitOfWork>();
//Services
builder.Services.AddScoped<IUserCommentService, UserCommentService>();
builder.Services.AddScoped<IUserProfileService, UserProfileService>();
builder.Services.AddScoped<IUserEventCalendarService, UserEventCalendarService>();
builder.Services.AddScoped<IAdminOverviewService, AdminOverviewService>();
builder.Services.AddScoped<IAdminEventDependentsService, AdminEventDependentsService>();
builder.Services.AddScoped<IAdminCommentService, AdminCommentService>();
builder.Services.AddScoped<IAdminUserService, AdminUserService>();
builder.Services.AddScoped<IAdminModerationPolicyService, AdminModerationPolicyService>();
//Moderation
builder.AddCommentModeration();
//Events
builder.AddEventCleanup();
//Validation
builder.Services.AddFluentValidationAutoValidation();
builder.Services.AddFluentValidationClientsideAdapters();

//Create Validators
builder.Services.AddScoped<IValidator<UserCommentCreateRequestDTO>, UserCommentCreateValidation>();
builder.Services.AddScoped<IValidator<UserProfileCreateRequestDTO>, UserProfileCreateValidation>();
builder.Services.AddScoped<IValidator<UserEventCalendarCreateRequestDTO>, UserEventCalendarCreateValidation>();
builder.Services.AddScoped<IValidator<RejectCommentsRequest>, RejectCommentsValidation>();
builder.Services.AddScoped<IValidator<ApproveCommentsRequest>, ApproveCommentsValidation>();
builder.Services.AddScoped<IValidator<RetryCommentsRequest>, RetryCommentsValidation>();
builder.Services.AddScoped<IValidator<ReleaseCommentsRequest>, ReleaseCommentsValidation>();
builder.Services.AddScoped<IValidator<UpdateModerationPolicyRequest>, UpdateModerationPolicyValidation>();
//Update Validators
builder.Services.AddScoped<IValidator<UserCommentUpdateRequestDTO>, UserCommentUpdateValidation>();
builder.Services.AddScoped<IValidator<UserProfileUpdateRequestDTO>, UserProfileUpdateValidation>();

builder.Services.AddHttpContextAccessor();

// File Storage
builder.Services.AddLocalFileStorage(builder.Configuration);

var app = builder.Build();
if (!app.Environment.IsEnvironment("Testing"))
{
    // The schema comes from migrations only. A failure here must stop the service: running
    // against a missing or mismatched schema would fail later, on the first request.
    using (var serviceScope = app.Services.CreateScope())
    {
        var context = serviceScope.ServiceProvider.GetRequiredService<UserProfileDbContext>();
        await context.Database.MigrateAsync();
        Console.WriteLine("Successfully applied database migrations");
    }

    using (var serviceScope = app.Services.CreateScope())
    {
        var services = serviceScope.ServiceProvider;
        try
        {
            await DataSeeder.SeedAsync(services);
        }
        catch (Exception ex)
        {
            Console.WriteLine("ERROR: Could not seed: " + ex.Message);
        }
    }
}

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
//CorrelationId
app.UseCorrelationId();

// Serve uploaded files as static files
var uploadPath = builder.Configuration["FileStorage:BasePath"] ?? "/app/uploads";
if (!app.Environment.IsEnvironment("Testing"))
{
    Directory.CreateDirectory(uploadPath);
    app.UseStaticFiles(new StaticFileOptions
    {
        FileProvider = new PhysicalFileProvider(uploadPath),
        RequestPath = "/uploads"
    });
}

//gRPC
app.MapGrpcService<UserProfileGrpcService>();

//app.UseHttpsRedirection();

app.UseAuthentication();
app.UseAuthorization();
app.UseMiddleware<UserProfileAutoProvisionMiddleware>();

app.MapControllers();

app.UseMiddleware<GlobalExceptionHandlingMiddleware>();

app.Run();

public partial class Program { }
