using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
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

namespace VenueService.IntegrationTests;

public class AdminOverviewCountsTests
{
    private const string CountsPath = "/api/venue/admin/overview-counts";

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("organizer", HttpStatusCode.Forbidden)]
    public async Task CountsRequireAnAdmin(string? role, HttpStatusCode expectedStatus)
    {
        using var factory = new TestFactory();
        using var client = CreateClient(factory, role);

        using var response = await client.GetAsync(CountsPath);

        Assert.Equal(expectedStatus, response.StatusCode);
    }

    [Fact]
    public async Task AdminGetsTheVenueTotal()
    {
        using var factory = new TestFactory();
        using var client = CreateClient(factory, "admin");

        var counts = await client.GetFromJsonAsync<JsonElement>(CountsPath);

        Assert.Equal(7, counts.GetProperty("totalVenues").GetInt32());
    }

    [Fact]
    public async Task CountFailureReturnsAnInternalServerError()
    {
        using var factory = new TestFactory { FailCount = true };
        using var client = CreateClient(factory, "admin");

        using var response = await client.GetAsync(CountsPath);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
    }

    private static HttpClient CreateClient(WebApplicationFactory<Program> factory, string? role)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        if (role is not null)
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Test", role);

        return client;
    }

    private sealed class TestFactory : WebApplicationFactory<Program>
    {
        public bool FailCount { get; init; }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureTestServices(services =>
            {
                services.AddAuthentication("Test").AddScheme<AuthenticationSchemeOptions, TestAuthHandler>("Test", _ => { });
                var repository = new Mock<IVenueRepository>(MockBehavior.Strict);
                if (FailCount)
                    repository.Setup(repo => repo.CountAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("Database unavailable"));
                else
                    repository.Setup(repo => repo.CountAsync(It.IsAny<CancellationToken>())).ReturnsAsync(7L);
                var uow = new Mock<IUOW>();
                uow.SetupGet(unit => unit.VenueRepository).Returns(repository.Object);
                services.RemoveAll<IUOW>();
                services.AddSingleton(uow.Object);
            });
        }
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
                _ => null
            };
            if (role is null)
                return Task.FromResult(AuthenticateResult.NoResult());

            var identity = new ClaimsIdentity(new[] { new Claim(ClaimTypes.Role, role) }, Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
        }
    }
}
