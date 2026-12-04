using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DAL.Entities;
using DAL.EntityConfig;
using Microsoft.Extensions.DependencyInjection;
using UserProfileService.IntegrationTests.Infrastructure;

namespace UserProfileService.IntegrationTests.Controllers;

public class AdminUsersTests : IDisposable
{
    private const string Path = "/api/users/admin/users";
    private readonly CustomWebApplicationFactory _factory = new();
    private readonly HttpClient _client;

    public AdminUsersTests()
    {
        _factory.InitializeDb();
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<UserProfileDbContext>();
        db.UserProfiles.AddRange(
            User("b", "Alice", "Smith", 3, "/uploads/alice.png"),
            User("a", "Bob", "ALICEson", 3),
            User("c", "Percent%", "Under_score", 3, hour: 12),
            User(TestAuthHandler.DefaultSub, "Test", "User", 1));
        db.SaveChanges();
        _client = _factory.CreateClient();
    }

    [Fact]
    public async Task AdminCanBrowseUsers()
    {
        using var response = await _client.GetAsync(Path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var page = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(new[] { "c", "a", "b", TestAuthHandler.DefaultSub }, Ids(page));
        Assert.Equal(4, page.GetProperty("totalCount").GetInt32());
        Assert.Equal(1, page.GetProperty("page").GetInt32());
        Assert.Equal(20, page.GetProperty("pageSize").GetInt32());
        Assert.Equal(JsonValueKind.Null, page.GetProperty("items")[1].GetProperty("avatarUrl").ValueKind);
        var user = page.GetProperty("items")[2];
        Assert.Equal("Alice", user.GetProperty("firstName").GetString());
        Assert.Equal("Smith", user.GetProperty("lastName").GetString());
        Assert.Equal("/uploads/alice.png", user.GetProperty("avatarUrl").GetString());
        Assert.Equal(new DateTime(2026, 3, 3), user.GetProperty("createdAt").GetDateTime());
        Assert.False(user.GetProperty("isSuspended").GetBoolean());
        Assert.Equal(6, user.EnumerateObject().Count());
    }

    [Fact]
    public async Task FormerPaginatedRouteResolvesAsAProfileId()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<UserProfileDbContext>();
        db.UserProfiles.Add(User("paginated", "Pat", "Smith", 1));
        db.SaveChanges();

        using var response = await _client.GetAsync("/api/users/UserProfile/paginated?page=2&pageSize=1");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var profile = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(JsonValueKind.Object, profile.ValueKind);
        Assert.Equal("paginated", profile.GetProperty("user_id").GetString());
    }

    [Theory]
    [InlineData(false, HttpStatusCode.Unauthorized)]
    [InlineData(true, HttpStatusCode.Forbidden)]
    public async Task ListRequiresAnAdmin(bool signedIn, HttpStatusCode expected)
    {
        if (signedIn) _client.DefaultRequestHeaders.Add("X-Test-Roles", "organizer");
        else _client.DefaultRequestHeaders.Authorization = null;
        using var response = await _client.GetAsync(Path);
        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData("search=%20aLiCe%20", new[] { "a", "b" })]
    [InlineData("search=smith", new[] { "b" })]
    [InlineData("search=bob", new[] { "a" })]
    [InlineData("search=%25", new[] { "c" })]
    [InlineData("search=_", new[] { "c" })]
    [InlineData("search=%25_", new string[0])]
    public async Task SearchMatchesEitherNameAsLiteralText(string query, string[] expected)
    {
        var page = await _client.GetFromJsonAsync<JsonElement>($"{Path}?{query}");
        Assert.Equal(expected, Ids(page));
        Assert.Equal(expected.Length, page.GetProperty("totalCount").GetInt32());
    }

    [Theory]
    [InlineData("page=1&pageSize=2", new[] { "c", "a" }, 1)]
    [InlineData("page=2&pageSize=2", new[] { "b", TestAuthHandler.DefaultSub }, 2)]
    [InlineData("page=3&pageSize=2", new string[0], 3)]
    public async Task TotalsCoverAllPages(string query, string[] expected, int number)
    {
        var page = await _client.GetFromJsonAsync<JsonElement>($"{Path}?{query}");
        Assert.Equal(expected, Ids(page));
        Assert.Equal(4, page.GetProperty("totalCount").GetInt32());
        Assert.Equal(number, page.GetProperty("page").GetInt32());
        Assert.Equal(2, page.GetProperty("pageSize").GetInt32());
    }

    [Theory]
    [InlineData("page=0")]
    [InlineData("page=-1")]
    [InlineData("page=2147483647")]
    [InlineData("page=abc")]
    [InlineData("pageSize=0")]
    [InlineData("pageSize=101")]
    public async Task InvalidPagingIsRejected(string query)
    {
        using var response = await _client.GetAsync($"{Path}?{query}");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private static UserProfile User(string id, string first, string last, int day, string? avatar = null, int hour = 0) => new()
    {
        user_id = id, first_name = first, last_name = last, bio = "", birth_date = new DateTime(2000, 1, 1),
        created_at = new DateTime(2026, 3, day, hour, 0, 0), avatar_url = avatar
    };

    private static string?[] Ids(JsonElement page) => page.GetProperty("items").EnumerateArray()
        .Select(item => item.GetProperty("userId").GetString()).ToArray();

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }
}
