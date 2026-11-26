using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DAL.Entities;
using DAL.EntityConfig;
using Microsoft.Extensions.DependencyInjection;
using UserProfileService.IntegrationTests.Infrastructure;

namespace UserProfileService.IntegrationTests.Controllers;

public class AdminOverviewCountsTests
{
    private const string CountsPath = "/api/users/admin/overview-counts";

    [Theory]
    [InlineData(false, HttpStatusCode.Unauthorized)]
    [InlineData(true, HttpStatusCode.Forbidden)]
    public async Task CountsRequireAnAdmin(bool signedIn, HttpStatusCode expectedStatus)
    {
        using var factory = new CustomWebApplicationFactory();
        factory.InitializeDb();
        using var client = factory.CreateClient();
        if (signedIn)
            client.DefaultRequestHeaders.Add("X-Test-Roles", "organizer");
        else
            client.DefaultRequestHeaders.Authorization = null;

        using var response = await client.GetAsync(CountsPath);

        Assert.Equal(expectedStatus, response.StatusCode);
    }

    [Fact]
    public async Task AdminGetsUserAndCommentTotalsAndCommentsFromSevenUtcDates()
    {
        using var factory = new CustomWebApplicationFactory();
        factory.InitializeDb();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<UserProfileDbContext>();
            DatabaseSeeder.Seed(db);
            var today = DateTime.UtcNow.Date;
            db.UserComments.AddRange(new[] { -7, -6, 0, 1 }.Select(day => new UserComment
            {
                user_id = "1",
                event_id = "event-1",
                comment = "A comment",
                rating = 4,
                added_at = today.AddDays(day)
            }));
            await db.SaveChangesAsync();
        }

        using var client = factory.CreateClient();
        var counts = await client.GetFromJsonAsync<JsonElement>(CountsPath);

        Assert.Equal(3, counts.GetProperty("totalUsers").GetInt32());
        Assert.Equal(4, counts.GetProperty("totalComments").GetInt32());
        Assert.Equal(2, counts.GetProperty("commentsLast7Days").GetInt32());
    }
}
