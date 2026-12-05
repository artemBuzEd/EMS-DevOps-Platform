using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DAL.Entities;
using DAL.EntityConfig;
using Microsoft.Extensions.DependencyInjection;
using UserProfileService.IntegrationTests.Infrastructure;

namespace UserProfileService.IntegrationTests.Controllers;

public class AdminEventDependentsTests
{
    private const string EventId = "abcdef000000000000000001";
    private const string Path = $"/api/users/admin/events/{EventId}/dependents";

    [Fact]
    public async Task AnonymousCallerCannotReadDependents()
    {
        using var factory = new CustomWebApplicationFactory();
        factory.InitializeDb();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = null;

        using var response = await client.GetAsync(Path);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task NonAdminCannotReadDependents()
    {
        using var factory = new CustomWebApplicationFactory();
        factory.InitializeDb();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-Roles", "organizer");

        using var response = await client.GetAsync(Path);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task AdminCountsEveryStatusForOnlyTheRequestedEvent()
    {
        using var factory = new CustomWebApplicationFactory();
        factory.InitializeDb();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<UserProfileDbContext>();
            DatabaseSeeder.Seed(db);
            db.UserComments.AddRange(
                Comment(EventId, CommentStatus.Published),
                Comment("ABCDEF000000000000000001", CommentStatus.Rejected),
                Comment("650000000000000000000002", CommentStatus.Published));
            db.UserEventCalendars.AddRange(
                Calendar(EventId, "Registered"),
                Calendar("ABCDEF000000000000000001", "Interested"),
                Calendar(EventId, "Attended"),
                Calendar("650000000000000000000002", "Registered"));
            await db.SaveChangesAsync();
        }
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(Path);
        var counts = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("no-store", response.Headers.CacheControl?.ToString());
        Assert.Equal(2, counts.GetProperty("comments").GetInt32());
        Assert.Equal(3, counts.GetProperty("calendarEntries").GetInt32());
    }

    [Theory]
    [InlineData("650000000000000000000099")]
    [InlineData("not-an-event-id")]
    public async Task UnknownOrMalformedEventIdReturnsZeros(string eventId)
    {
        using var factory = new CustomWebApplicationFactory();
        factory.InitializeDb();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<UserProfileDbContext>();
            DatabaseSeeder.Seed(db);
            db.UserComments.Add(Comment("not-an-event-id", CommentStatus.Rejected));
            db.UserEventCalendars.Add(Calendar("not-an-event-id", "Interested"));
            await db.SaveChangesAsync();
        }
        using var client = factory.CreateClient();

        using var response = await client.GetAsync($"/api/users/admin/events/{eventId}/dependents");
        var counts = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, counts.GetProperty("comments").GetInt32());
        Assert.Equal(0, counts.GetProperty("calendarEntries").GetInt32());
    }

    private static UserComment Comment(string eventId, CommentStatus status) => new()
    {
        user_id = "1", event_id = eventId, comment = "A comment", rating = 4, status = status
    };

    private static UserEventCalendar Calendar(string eventId, string status) => new()
    {
        user_id = "1", event_id = eventId, status = status
    };
}
