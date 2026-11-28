using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DAL.Entities;
using DAL.EntityConfig;
using Microsoft.Extensions.DependencyInjection;
using UserProfileService.IntegrationTests.Infrastructure;

namespace UserProfileService.IntegrationTests.Controllers;

public class AdminCommentsTests : IDisposable
{
    private const string CommentsPath = "/api/users/admin/comments";

    private readonly CustomWebApplicationFactory _factory = new();
    private readonly HttpClient _client;

    public AdminCommentsTests()
    {
        _factory.InitializeDb();
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<UserProfileDbContext>();
        DatabaseSeeder.Seed(db);
        // Ids deliberately disagree with dates, and two comments share a date.
        db.UserComments.AddRange(
            Comment(1, "1", "event-a", 5, "Great show", day: 2),
            Comment(2, "2", "event-b", 1, "Terrible SPAM link", day: 3),
            Comment(3, "1", "event-b", 3, "Average night", day: 1),
            Comment(4, "2", "event-a", 3, "Loved the spam sandwiches", day: 2));
        db.SaveChanges();
        _client = _factory.CreateClient();
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [Theory]
    [InlineData(false, HttpStatusCode.Unauthorized)]
    [InlineData(true, HttpStatusCode.Forbidden)]
    public async Task ListRequiresAnAdmin(bool signedIn, HttpStatusCode expectedStatus)
    {
        if (signedIn)
            _client.DefaultRequestHeaders.Add("X-Test-Roles", "organizer");
        else
            _client.DefaultRequestHeaders.Authorization = null;

        using var response = await _client.GetAsync(CommentsPath);

        Assert.Equal(expectedStatus, response.StatusCode);
    }

    [Fact]
    public async Task AdminGetsEveryCommentNewestFirstByDateThenId()
    {
        using var response = await _client.GetAsync(CommentsPath);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var page = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(new[] { 2, 4, 1, 3 }, Ids(page));
        Assert.Equal(4, page.GetProperty("totalCount").GetInt32());
        Assert.Equal(1, page.GetProperty("page").GetInt32());
        Assert.Equal(20, page.GetProperty("pageSize").GetInt32());

        var newest = page.GetProperty("items")[0];
        Assert.Equal("2", newest.GetProperty("authorId").GetString());
        Assert.Equal("Alice", newest.GetProperty("authorFirstName").GetString());
        Assert.Equal("Smith", newest.GetProperty("authorLastName").GetString());
        Assert.Equal("event-b", newest.GetProperty("eventId").GetString());
        Assert.Equal("Terrible SPAM link", newest.GetProperty("text").GetString());
        Assert.Equal(1, newest.GetProperty("rating").GetInt32());
        Assert.Equal(new DateTime(2026, 3, 3), newest.GetProperty("addedAt").GetDateTime());
    }

    [Theory]
    [InlineData("eventId=event-a", new[] { 4, 1 })]
    [InlineData("authorId=1", new[] { 1, 3 })]
    [InlineData("rating=3", new[] { 4, 3 })]
    [InlineData("rating=0", new int[0])]
    [InlineData("from=2026-03-02", new[] { 2, 4, 1 })]
    [InlineData("to=2026-03-02", new[] { 4, 1, 3 })]
    [InlineData("from=2026-03-02&to=2026-03-02", new[] { 4, 1 })]
    [InlineData("to=9999-12-31", new[] { 2, 4, 1, 3 })]
    [InlineData("search=spam", new[] { 2, 4 })]
    [InlineData("search=%20SPAM%20", new[] { 2, 4 })]
    [InlineData("search=%25", new int[0])] // wildcards are ordinary text
    [InlineData("eventId=event-b&authorId=1", new[] { 3 })]
    [InlineData("eventId=&authorId=&rating=&from=&to=&search=", new[] { 2, 4, 1, 3 })]
    public async Task AdminFiltersComments(string query, int[] expectedIds)
    {
        var page = await _client.GetFromJsonAsync<JsonElement>($"{CommentsPath}?{query}");

        Assert.Equal(expectedIds, Ids(page));
        Assert.Equal(expectedIds.Length, page.GetProperty("totalCount").GetInt32());
    }

    [Theory]
    [InlineData("page=2&pageSize=3", new[] { 3 }, 4, 2, 3)]
    [InlineData("rating=3&pageSize=1", new[] { 4 }, 2, 1, 1)]
    [InlineData("page=5&pageSize=3", new int[0], 4, 5, 3)]
    public async Task TotalCountCoversEveryMatchNotJustThePage(
        string query, int[] expectedIds, int totalCount, int pageNumber, int pageSize)
    {
        var page = await _client.GetFromJsonAsync<JsonElement>($"{CommentsPath}?{query}");

        Assert.Equal(expectedIds, Ids(page));
        Assert.Equal(totalCount, page.GetProperty("totalCount").GetInt32());
        Assert.Equal(pageNumber, page.GetProperty("page").GetInt32());
        Assert.Equal(pageSize, page.GetProperty("pageSize").GetInt32());
    }

    [Theory]
    [InlineData("page=0")]
    [InlineData("page=2147483647")]
    [InlineData("pageSize=0")]
    [InlineData("pageSize=101")]
    [InlineData("rating=6")]
    [InlineData("from=yesterday")]
    public async Task InvalidQueryIsRejected(string query)
    {
        using var response = await _client.GetAsync($"{CommentsPath}?{query}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private static int[] Ids(JsonElement page) =>
        page.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetInt32()).ToArray();

    private static UserComment Comment(int id, string author, string eventId, int rating, string text, int day) => new()
    {
        id = id,
        user_id = author,
        event_id = eventId,
        rating = rating,
        comment = text,
        added_at = new DateTime(2026, 3, day)
    };
}
