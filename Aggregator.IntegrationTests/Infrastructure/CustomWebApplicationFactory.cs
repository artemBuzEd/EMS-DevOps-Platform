using EventCatalogApi.Protos;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Moq;
using UserProfileApi.Protos;

namespace Aggregator.IntegrationTests.Infrastructure;

public sealed class CustomWebApplicationFactory : WebApplicationFactory<Program>
{
    public Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> SendDownstreamAsync { get; init; } =
        (_, _) => throw new InvalidOperationException("Unexpected downstream request.");

    // Strict: a test sets up each EventCatalog call it expects.
    public Mock<EventCatalog.EventCatalogClient> EventCatalogClient { get; } = new(MockBehavior.Strict);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("services:UserProfileService:https:0", "https://localhost:7146");
        builder.UseSetting("services:EventCatalogService:https:0", "https://localhost:7159");
        builder.UseSetting("services:VenueService:http:0", "http://localhost:5069");

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<EventCatalog.EventCatalogClient>();
            services.RemoveAll<UserProfile.UserProfileClient>();
            services.AddSingleton(EventCatalogClient.Object);
            services.AddSingleton(new Mock<UserProfile.UserProfileClient>(MockBehavior.Strict).Object);

            services.AddAuthentication(TestAuthHandler.SchemeName)
                .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });

            foreach (var name in new[] { "UserProfileService", "EventCatalogService", "VenueService" })
            {
                services.AddHttpClient(name)
                    .ConfigurePrimaryHttpMessageHandler(() => new DownstreamHandler(SendDownstreamAsync));
            }
        });
    }

    private sealed class DownstreamHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            send(request, cancellationToken);
    }
}
