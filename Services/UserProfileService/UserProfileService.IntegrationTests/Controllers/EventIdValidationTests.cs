using System.Net;
using System.Net.Http.Json;
using UserProfileService.IntegrationTests.Infrastructure;
using DAL.EntityConfig;
using Microsoft.Extensions.DependencyInjection;

namespace UserProfileService.IntegrationTests.Controllers;

public class EventIdValidationTests
{
    [Fact]
    public async Task CommentAndCalendarAcceptValidEventIdsWithoutCheckingExistence()
    {
        using var factory = new CustomWebApplicationFactory();
        factory.InitializeDb();
        using (var scope = factory.Services.CreateScope())
            DatabaseSeeder.Seed(scope.ServiceProvider.GetRequiredService<UserProfileDbContext>());
        using var client = factory.CreateClient();

        using var comment = await client.PostAsJsonAsync("/api/users/UserComment", new
        {
            event_id = "ABCDEF000000000000000001", comment = "Comment", rating = 3
        });
        using var calendar = await client.PostAsJsonAsync("/api/users/UserEventCalendar", new
        {
            event_id = "ABCDEF000000000000000002", status = "Interested"
        });

        Assert.Equal(HttpStatusCode.Created, comment.StatusCode);
        Assert.Equal(HttpStatusCode.Created, calendar.StatusCode);
    }

    [Theory]
    [InlineData("not-an-event-id")]
    [InlineData("65000000000000000000000g")]
    [InlineData("650000000000000000000001\n")]
    public async Task CommentAndCalendarRejectMalformedEventIds(string eventId)
    {
        using var factory = new CustomWebApplicationFactory();
        factory.InitializeDb();
        using var client = factory.CreateClient();

        using var comment = await client.PostAsJsonAsync("/api/users/UserComment", new
        {
            event_id = eventId, comment = "Comment", rating = 3
        });
        using var calendar = await client.PostAsJsonAsync("/api/users/UserEventCalendar", new
        {
            event_id = eventId, status = "Interested"
        });

        Assert.Equal(HttpStatusCode.BadRequest, comment.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, calendar.StatusCode);
    }
}
