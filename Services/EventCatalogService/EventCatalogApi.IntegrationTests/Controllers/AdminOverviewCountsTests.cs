using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Domain.Entities;
using Domain.ValueObjects;
using EventCatalogApi.IntegrationTests.Infrastructure;

namespace EventCatalogApi.IntegrationTests.Controllers;

public class AdminOverviewCountsTests
{
    private const string CountsPath = "/api/events/admin/overview-counts";

    [Theory]
    [InlineData(false, HttpStatusCode.Unauthorized)]
    [InlineData(true, HttpStatusCode.Forbidden)]
    public async Task CountsRequireAnAdmin(bool signedIn, HttpStatusCode expectedStatus)
    {
        using var factory = new CustomWebApplicationFactory();
        using var client = factory.CreateClient();
        if (signedIn)
            client.DefaultRequestHeaders.Add("X-Test-Roles", "organizer");
        else
            client.DefaultRequestHeaders.Authorization = null;

        using var response = await client.GetAsync(CountsPath);

        Assert.Equal(expectedStatus, response.StatusCode);
    }

    [Fact]
    public async Task AdminGetsTotalEventsAndEventsWithAFutureStart()
    {
        using var factory = new CustomWebApplicationFactory();
        var now = DateTime.UtcNow;
        await factory.Repository.AddAsync(CreateEvent(now.AddDays(-2), now.AddDays(-1)));
        await factory.Repository.AddAsync(CreateEvent(now.AddDays(-1), now.AddDays(1)));
        await factory.Repository.AddAsync(CreateEvent(now.AddDays(1), now.AddDays(2)));
        using var client = factory.CreateClient();

        var counts = await client.GetFromJsonAsync<JsonElement>(CountsPath);

        Assert.Equal(3, counts.GetProperty("totalEvents").GetInt32());
        Assert.Equal(1, counts.GetProperty("upcomingEvents").GetInt32());
    }

    private static Event CreateEvent(DateTime start, DateTime end) => new(
        "Concert", "A concert at the main hall", new EventDateRange(start, end),
        new Location("1 Main Street", "Kyiv", "Ukraine"), new EventCategory("Music", "Music events"),
        TestAuthHandler.TestUserSub, "1", 100);
}
