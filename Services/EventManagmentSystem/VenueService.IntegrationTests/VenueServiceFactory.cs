using System.Data;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Encodings.Web;
using EMS.DAL.ADO.NET.Repositories;
using EMS.DAL.ADO.NET.Repositories.Contracts;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using RegistrationService.Services;

namespace VenueService.IntegrationTests;

internal sealed class VenueServiceFactory(IVenueRepository repository, IUpcomingEventsChecker? upcomingEventsChecker = null,
    IDbTransaction? transaction = null)
    : WebApplicationFactory<Program>
{
    public HttpClient CreateClientForRole(string? role)
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        if (role is not null)
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Test", role);

        return client;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureTestServices(services =>
        {
            services.AddAuthentication("Test").AddScheme<AuthenticationSchemeOptions, TestAuthHandler>("Test", _ => { });
            services.RemoveAll<IUOW>();
            services.AddScoped<IUOW>(_ => new UOW(Mock.Of<IEventRepository>(), repository, Mock.Of<IUserRepository>(),
                transaction ?? Mock.Of<IDbTransaction>()));
            if (upcomingEventsChecker is not null)
            {
                services.RemoveAll<IUpcomingEventsChecker>();
                services.AddSingleton(upcomingEventsChecker);
            }
        });
    }

    private sealed class TestAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var role = Request.Headers.Authorization.ToString() switch
            {
                "Test admin" => "admin",
                "Test organizer" => "organizer",
                "Test user" => "user",
                _ => null
            };
            if (role is null)
                return Task.FromResult(AuthenticateResult.NoResult());

            var identity = new ClaimsIdentity(new[] { new Claim(ClaimTypes.Role, role) }, Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
        }
    }
}
