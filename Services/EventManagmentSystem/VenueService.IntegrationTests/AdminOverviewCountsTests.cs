using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EMS.DAL.ADO.NET.Repositories.Contracts;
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
        using var factory = CreateFactory();
        using var client = factory.CreateClientForRole(role);

        using var response = await client.GetAsync(CountsPath);

        Assert.Equal(expectedStatus, response.StatusCode);
    }

    [Fact]
    public async Task AdminGetsTheVenueTotal()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClientForRole("admin");

        var counts = await client.GetFromJsonAsync<JsonElement>(CountsPath);

        Assert.Equal(7, counts.GetProperty("totalVenues").GetInt32());
    }

    [Fact]
    public async Task CountFailureReturnsAnInternalServerError()
    {
        using var factory = CreateFactory(failCount: true);
        using var client = factory.CreateClientForRole("admin");

        using var response = await client.GetAsync(CountsPath);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
    }

    private static VenueServiceFactory CreateFactory(bool failCount = false)
    {
        var repository = new Mock<IVenueRepository>(MockBehavior.Strict);
        var count = repository.Setup(repo => repo.CountAsync(It.IsAny<CancellationToken>()));
        if (failCount)
            count.ThrowsAsync(new InvalidOperationException("Database unavailable"));
        else
            count.ReturnsAsync(7L);

        return new VenueServiceFactory(repository.Object);
    }
}
