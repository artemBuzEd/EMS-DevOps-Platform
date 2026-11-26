using EventCatalogApi.Protos;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Moq;
using UserProfileApi.Protos;

namespace Aggregator.IntegrationTests.Infrastructure;

public sealed class CustomWebApplicationFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<EventCatalog.EventCatalogClient>();
            services.RemoveAll<UserProfile.UserProfileClient>();
            services.AddSingleton(new Mock<EventCatalog.EventCatalogClient>(MockBehavior.Strict).Object);
            services.AddSingleton(new Mock<UserProfile.UserProfileClient>(MockBehavior.Strict).Object);
        });
    }
}
