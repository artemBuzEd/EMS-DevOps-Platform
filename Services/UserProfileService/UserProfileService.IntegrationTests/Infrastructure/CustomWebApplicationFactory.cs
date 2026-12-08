using System.Net.Http.Headers;
using BLL.Keycloak;
using BLL.Events;
using BLL.Moderation;
using BLL.Services;
using Common.FileStorage;
using DAL.EntityConfig;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace UserProfileService.IntegrationTests.Infrastructure;

public class CustomWebApplicationFactory : WebApplicationFactory<Program>
{
    private readonly SqliteConnection _connection;
    private readonly string _testUploadPath;

    public FakeKeycloakAdminClient Keycloak { get; } = new();

    public FailingProfileWrites ProfileWrites { get; } = new();

    public FakeModerationRequestChannel Moderation { get; } = new();

    public InterleavedWrites Interleaved { get; } = new();

    public int? PendingAlertMinutes { get; init; }

    public CapturingLogger<AdminUserService> AdminUserLogs { get; } = new();

    public CapturingLogger<AdminCommentService> AdminCommentLogs { get; } = new();

    public CapturingLogger<EventDeletedHandler> EventDeletedLogs { get; } = new();

    public CapturingLogger<AdminModerationPolicyService> PolicyLogs { get; } = new();

    public CustomWebApplicationFactory()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        _testUploadPath = Path.Combine(Path.GetTempPath(), $"ems-test-uploads-{Guid.NewGuid()}");
        Directory.CreateDirectory(_testUploadPath);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        builder.UseSetting("FileStorage:BasePath", _testUploadPath);
        builder.UseSetting("FileStorage:BaseUrl", "/uploads");
        if (PendingAlertMinutes is { } minutes)
            builder.UseSetting("Moderation:PendingAlertMinutes", minutes.ToString());

        builder.ConfigureServices(services =>
        {
            var dbDescriptors = services
                .Where(d => d.ServiceType == typeof(DbContextOptions<UserProfileDbContext>))
                .ToList();
            foreach (var d in dbDescriptors)
                services.Remove(d);

            services.AddDbContext<UserProfileDbContext>(options =>
                options.UseSqlite(_connection).AddInterceptors(ProfileWrites, Interleaved));
            
            var cacheDescriptors = services
                .Where(d => d.ServiceType == typeof(IDistributedCache))
                .ToList();
            foreach (var d in cacheDescriptors)
                services.Remove(d);

            services.AddDistributedMemoryCache();

            services.AddAuthentication(defaultScheme: TestAuthHandler.SchemeName)
                .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(
                    TestAuthHandler.SchemeName, _ => { });

            var fileStorageDescriptors = services
                .Where(d => d.ServiceType == typeof(IFileStorage))
                .ToList();
            foreach (var d in fileStorageDescriptors)
                services.Remove(d);

            services.AddSingleton<IFileStorage>(new LocalFileStorage(_testUploadPath, "/uploads"));

            services.RemoveAll<IKeycloakAdminClient>();
            services.AddSingleton<IKeycloakAdminClient>(Keycloak);

            services.AddSingleton<IModerationRequestChannel>(Moderation);

            services.AddSingleton<ILogger<AdminUserService>>(AdminUserLogs);
            services.AddSingleton<ILogger<AdminCommentService>>(AdminCommentLogs);
            services.AddSingleton<ILogger<EventDeletedHandler>>(EventDeletedLogs);
            services.AddSingleton<ILogger<AdminModerationPolicyService>>(PolicyLogs);
        });
    }

    protected override void ConfigureClient(HttpClient client)
    {
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(TestAuthHandler.SchemeName);
    }
    
    public void InitializeDb()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<UserProfileDbContext>();
        db.Database.EnsureCreated(); // Runs once on the shared open connection
    }
    
    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            _connection.Dispose();
            if (Directory.Exists(_testUploadPath))
                Directory.Delete(_testUploadPath, true);
        }
    }
}