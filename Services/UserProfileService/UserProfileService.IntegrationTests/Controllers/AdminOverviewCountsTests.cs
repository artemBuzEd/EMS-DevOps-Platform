using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DAL.Entities;
using DAL.EntityConfig;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using UserProfileService.IntegrationTests.Infrastructure;

namespace UserProfileService.IntegrationTests.Controllers;

public class AdminOverviewCountsTests
{
    private const string CountsPath = "/api/users/admin/overview-counts";
    private const string CommentsUrl = "/api/users/UserComment";
    private const string EventId = "6500000000000000000000ab";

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

    // null leaves the setting at its default of five minutes
    [Theory]
    [InlineData(null, 4, 6)]
    [InlineData(30, 29, 31)]
    public async Task OverdueCountsPendingCommentsWaitingLongerThanTheSetting(int? setting, int within, int beyond)
    {
        using var factory = new CustomWebApplicationFactory { PendingAlertMinutes = setting };
        factory.InitializeDb();
        using var client = factory.CreateClient();
        Seed(factory);
        var recent = await CreateComment(client, "Recent");
        var overdue = await CreateComment(client, "Overdue");
        var inReview = await CreateComment(client, "In review");
        await Age(factory, recent, within);
        await Age(factory, overdue, beyond);
        await Age(factory, inReview, beyond);
        await factory.DeliverResultAsync(ModerationPipeline.Scored(
            await factory.RequestForAsync(inReview), 0.05, 0.85, 0.10, "offensive"));

        (await OverdueCount(client)).Should().Be(1);
    }

    [Theory]
    [InlineData("edit")]
    [InlineData("retry")]
    public async Task ANewAttemptRestartsTheWaitForTheOverviewAndTheAuthor(string cause)
    {
        using var factory = new CustomWebApplicationFactory();
        factory.InitializeDb();
        using var client = factory.CreateClient();
        Seed(factory);
        var id = await CreateComment(client, "Waiting");
        await Age(factory, id, 20);
        (await OverdueCount(client)).Should().Be(1);
        var before = DateTime.UtcNow;

        using var response = cause == "edit"
            ? await client.PutAsJsonAsync($"{CommentsUrl}/{id}", new { comment = "Reworded", rating = 4 })
            : await client.PostAsJsonAsync("/api/users/admin/comments/retry", new { ids = new[] { id } });

        response.IsSuccessStatusCode.Should().BeTrue();
        (await OverdueCount(client)).Should().Be(0);
        var mine = await client.GetFromJsonAsync<JsonElement>($"{CommentsUrl}/ByUserId/{TestAuthHandler.DefaultSub}");
        mine.EnumerateArray().Single().GetProperty("awaiting_since").GetDateTime().Should().BeOnOrAfter(before);
    }

    // the author is shown the label at once for such a comment so it counts as overdue too
    [Fact]
    public async Task PendingCommentWithNoRequestIsOverdue()
    {
        using var factory = new CustomWebApplicationFactory();
        factory.InitializeDb();
        using var client = factory.CreateClient();
        Seed(factory);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<UserProfileDbContext>();
            db.UserComments.Add(new UserComment
            {
                user_id = "1", event_id = EventId, comment = "Orphan", rating = 4, status = CommentStatus.Pending
            });
            await db.SaveChangesAsync();
        }

        (await OverdueCount(client)).Should().Be(1);
    }

    // the caller authors the comments so it needs a profile
    private static void Seed(CustomWebApplicationFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<UserProfileDbContext>();
        DatabaseSeeder.Seed(db);
    }

    private static async Task<int> CreateComment(HttpClient client, string text)
    {
        using var response = await client.PostAsJsonAsync(CommentsUrl,
            new { event_id = EventId, comment = text, rating = 4 });
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
    }

    private static async Task Age(CustomWebApplicationFactory factory, int commentId, int minutes)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<UserProfileDbContext>();
        var requestedAt = DateTime.UtcNow.AddMinutes(-minutes);
        await db.ModerationOutbox.Where(request => request.comment_id == commentId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(request => request.created_at, requestedAt));
    }

    private static async Task<int> OverdueCount(HttpClient client) =>
        (await client.GetFromJsonAsync<JsonElement>(CountsPath)).GetProperty("overduePendingComments").GetInt32();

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
