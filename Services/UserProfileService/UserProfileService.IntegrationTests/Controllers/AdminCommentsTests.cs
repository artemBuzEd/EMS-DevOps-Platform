using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DAL.Entities;
using DAL.EntityConfig;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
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
    [InlineData("Pending", 5)]
    [InlineData("InReview", 6)]
    public async Task AdminSeesAndFiltersCommentsWaitingForModeration(string status, int expectedId)
    {
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<UserProfileDbContext>();
            var pending = Comment(5, "1", "event-c", 4, "Waiting for a score", day: 4);
            pending.status = CommentStatus.Pending;
            var inReview = Comment(6, "2", "event-c", 2, "Waiting for an admin", day: 5);
            inReview.status = CommentStatus.InReview;
            db.UserComments.AddRange(pending, inReview);
            db.SaveChanges();
        }

        var page = await _client.GetFromJsonAsync<JsonElement>($"{CommentsPath}?status={status}");
        var counts = await _client.GetFromJsonAsync<JsonElement>("/api/users/admin/overview-counts");

        Assert.Equal(new[] { expectedId }, Ids(page));
        Assert.Equal(status, page.GetProperty("items")[0].GetProperty("status").GetString());
        Assert.Equal(6, counts.GetProperty("totalComments").GetInt64());
    }

    [Theory]
    [InlineData("page=0")]
    [InlineData("page=2147483647")]
    [InlineData("pageSize=0")]
    [InlineData("pageSize=101")]
    [InlineData("rating=6")]
    [InlineData("from=yesterday")]
    [InlineData("status=AwaitingReview")]
    [InlineData("status=42")]
    public async Task InvalidQueryIsRejected(string query)
    {
        using var response = await _client.GetAsync($"{CommentsPath}?{query}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ModerationReportsChangedSkippedAndMissingIdsAndFiltersByCurrentStatus()
    {
        using var first = await _client.PostAsJsonAsync($"{CommentsPath}/reject",
            new { items = AtFirstVersion(2), reasonCode = "spam" });
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        using var reject = await _client.PostAsJsonAsync($"{CommentsPath}/reject",
            new { items = AtFirstVersion(1, 2, 3, 99), reasonCode = "hate" });
        await AssertResult(reject, changed: [1, 3], skipped: [2], notFound: [99]);

        var rejected = await _client.GetFromJsonAsync<JsonElement>($"{CommentsPath}?status=Rejected");
        Assert.Equal(new[] { 2, 1, 3 }, Ids(rejected));
        Assert.Equal(3, rejected.GetProperty("totalCount").GetInt32());
        Assert.All(rejected.GetProperty("items").EnumerateArray(),
            item => Assert.Equal("Rejected", item.GetProperty("status").GetString()));
        Assert.Equal(new[] { "spam", "hate", "hate" }, rejected.GetProperty("items").EnumerateArray()
            .Select(item => item.GetProperty("reasonCode").GetString()));

        var published = await _client.GetFromJsonAsync<JsonElement>($"{CommentsPath}?status=Published");
        Assert.Equal(new[] { 4 }, Ids(published));
        Assert.Equal("Published", published.GetProperty("items")[0].GetProperty("status").GetString());

        var all = await _client.GetFromJsonAsync<JsonElement>(CommentsPath);
        Assert.Equal(new[] { 2, 4, 1, 3 }, Ids(all));
        var counts = await _client.GetFromJsonAsync<JsonElement>("/api/users/admin/overview-counts");
        Assert.Equal(4, counts.GetProperty("totalComments").GetInt32());

        using var restore = await _client.PostAsJsonAsync($"{CommentsPath}/2/restore", new { version = 1 });
        await AssertResult(restore, changed: [2], skipped: [], notFound: []);
        using var restoreAgain = await _client.PostAsJsonAsync($"{CommentsPath}/2/restore", new { version = 1 });
        await AssertResult(restoreAgain, changed: [], skipped: [2], notFound: []);
        using var restoreMissing = await _client.PostAsJsonAsync($"{CommentsPath}/99/restore", new { version = 1 });
        await AssertResult(restoreMissing, changed: [], skipped: [], notFound: [99]);
    }

    [Theory]
    [InlineData("spam", null)]
    [InlineData("toxic", null)]
    [InlineData("harassment", null)]
    [InlineData("hate", null)]
    [InlineData("off-topic", null)]
    [InlineData("other", "Repeated links")]
    public async Task RejectPersistsReasonInAdminList(string reasonCode, string? note)
    {
        using var response = await _client.PostAsJsonAsync($"{CommentsPath}/reject",
            new { items = AtFirstVersion(1), reasonCode, note });
        await AssertResult(response, changed: [1], skipped: [], notFound: []);

        var rejected = await _client.GetFromJsonAsync<JsonElement>($"{CommentsPath}?status=Rejected");
        Assert.Equal(new[] { 1 }, Ids(rejected));
        var item = rejected.GetProperty("items")[0];
        Assert.Equal("Rejected", item.GetProperty("status").GetString());
        Assert.Equal(reasonCode, item.GetProperty("reasonCode").GetString());
    }

    [Fact]
    public async Task RejectStoresTrainingSampleFromTheAdminDecision()
    {
        using var response = await _client.PostAsJsonAsync($"{CommentsPath}/reject",
            new { items = AtFirstVersion(1), reasonCode = "other", note = "  Repeated unrelated links  " });
        await AssertResult(response, changed: [1], skipped: [], notFound: []);

        var sample = Assert.Single(await GetTrainingSamplesAsync());
        Assert.Equal(1, sample.comment_id);
        Assert.Equal("Great show", sample.text);
        Assert.Equal(TrainingSampleDecision.Rejected, sample.decision);
        Assert.Equal("other", sample.reason_code);
        Assert.Equal("Repeated unrelated links", sample.note);
        Assert.Equal(LabelSource.Admin, sample.label_source);
        Assert.Equal(sample.created_at, sample.updated_at);
    }

    [Fact]
    public async Task RestoreUpdatesTheSameTrainingSampleAndClearsItsReasonAndNote()
    {
        using var reject = await _client.PostAsJsonAsync($"{CommentsPath}/reject",
            new { items = AtFirstVersion(1), reasonCode = "other", note = "Repeated links" });
        await AssertResult(reject, changed: [1], skipped: [], notFound: []);
        var rejected = Assert.Single(await GetTrainingSamplesAsync());

        using var restore = await _client.PostAsJsonAsync($"{CommentsPath}/1/restore", new { version = 1 });
        await AssertResult(restore, changed: [1], skipped: [], notFound: []);

        var restored = Assert.Single(await GetTrainingSamplesAsync());
        Assert.Equal(rejected.comment_id, restored.comment_id);
        Assert.Equal("Great show", restored.text);
        Assert.Equal(TrainingSampleDecision.Published, restored.decision);
        Assert.Null(restored.reason_code);
        Assert.Null(restored.note);
        Assert.Equal(LabelSource.Admin, restored.label_source);
        Assert.Equal(rejected.created_at, restored.created_at);
        Assert.True(restored.updated_at > rejected.updated_at);
    }

    [Fact]
    public async Task BulkRejectStoresSamplesOnlyForChangedComments()
    {
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<UserProfileDbContext>();
            await db.UserComments.Where(c => c.id == 2)
                .ExecuteUpdateAsync(setters => setters.SetProperty(c => c.status, CommentStatus.Rejected));
        }

        using var reject = await _client.PostAsJsonAsync($"{CommentsPath}/reject",
            new { items = AtFirstVersion(1, 2, 3, 99), reasonCode = "hate" });
        await AssertResult(reject, changed: [1, 3], skipped: [2], notFound: [99]);

        var samples = await GetTrainingSamplesAsync();
        Assert.Equal(new[] { 1, 3 }, samples.Select(sample => sample.comment_id));
        Assert.Equal(new[] { "Great show", "Average night" }, samples.Select(sample => sample.text));
        Assert.All(samples, sample => Assert.Equal("hate", sample.reason_code));
    }

    [Fact]
    public async Task AuthorDeletingACommentKeepsItsTrainingSample()
    {
        using var reject = await _client.PostAsJsonAsync($"{CommentsPath}/reject",
            new { items = AtFirstVersion(1), reasonCode = "spam" });
        await AssertResult(reject, changed: [1], skipped: [], notFound: []);
        Assert.Single(await GetTrainingSamplesAsync());

        using var restore = await _client.PostAsJsonAsync($"{CommentsPath}/1/restore", new { version = 1 });
        await AssertResult(restore, changed: [1], skipped: [], notFound: []);
        var restored = Assert.Single(await GetTrainingSamplesAsync());

        using var request = new HttpRequestMessage(HttpMethod.Delete, "/api/users/UserComment/1");
        request.Headers.Add("X-Test-Sub", "1");
        request.Headers.Add("X-Test-Roles", "user");
        using var delete = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<UserProfileDbContext>();
        Assert.False(await db.UserComments.AnyAsync(c => c.id == 1));
        var kept = Assert.Single(await db.TrainingSamples.ToListAsync());
        Assert.Equal(1, kept.comment_id);
        Assert.Equal(restored.text, kept.text);
        Assert.Equal(restored.decision, kept.decision);
        Assert.Equal(restored.updated_at, kept.updated_at);
    }

    [Fact]
    public async Task TrainingSampleTableHasNoAuthorDataOrForeignKeys()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<UserProfileDbContext>();
        var columns = await db.Database.SqlQueryRaw<string>(
            """SELECT name AS "Value" FROM pragma_table_info('TrainingSample')""").ToListAsync();
        Assert.Equal(new[]
        {
            "comment_id", "created_at", "decision", "hate_probability", "label_source", "model_label",
            "model_version", "neither_probability", "note", "offensive_probability", "reason_code", "text",
            "toxicity_score", "updated_at"
        }, columns.Order());

        var foreignKeys = await db.Database.SqlQueryRaw<string>(
            """SELECT "table" AS "Value" FROM pragma_foreign_key_list('TrainingSample')""").ToListAsync();
        Assert.Empty(foreignKeys);
    }

    [Fact]
    public async Task RejectCountsDuplicateIdsOnce()
    {
        using var reject = await _client.PostAsJsonAsync($"{CommentsPath}/reject",
            new { items = AtFirstVersion(1, 1, 99, 99), reasonCode = "spam" });
        await AssertResult(reject, changed: [1], skipped: [], notFound: [99]);

        var rejected = await _client.GetFromJsonAsync<JsonElement>($"{CommentsPath}?status=Rejected");
        Assert.Equal(new[] { 1 }, Ids(rejected));

        using var rejectAgain = await _client.PostAsJsonAsync($"{CommentsPath}/reject",
            new { items = AtFirstVersion(1, 1), reasonCode = "spam" });
        await AssertResult(rejectAgain, changed: [], skipped: [1], notFound: []);
    }

    [Theory]
    [InlineData("""
        CREATE TRIGGER FailSecondCommentStatusUpdate
        BEFORE UPDATE OF status ON "UserComment"
        WHEN NEW.status <> OLD.status AND EXISTS (
            SELECT 1 FROM "UserComment" WHERE status = NEW.status AND id <> OLD.id
        )
        BEGIN
            SELECT RAISE(FAIL, 'Second comment status update failed');
        END;
        """, "Second comment status update failed")]
    [InlineData("""
        CREATE TRIGGER FailSecondTrainingSampleInsert
        BEFORE INSERT ON "TrainingSample"
        WHEN EXISTS (SELECT 1 FROM "TrainingSample")
        BEGIN
            SELECT RAISE(FAIL, 'Second training sample insert failed');
        END;
        """, "Second training sample insert failed")]
    public async Task RejectRollsBackAllChangesAndKeepsAuthorCachesWhenAWriteFails(string trigger, string expectedError)
    {
        var cache = _factory.Services.GetRequiredService<IDistributedCache>();
        var authorCaches = new Dictionary<string, byte[]>();
        foreach (var authorId in new[] { "1", "2" })
        {
            using var comments = await _client.GetAsync($"/api/users/UserComment/ByUserId/{authorId}");
            comments.EnsureSuccessStatusCode();
            var cacheKey = $"userComments_userId:{authorId}";
            var entry = await cache.GetAsync(cacheKey);
            Assert.NotNull(entry);
            authorCaches.Add(cacheKey, entry);
        }

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<UserProfileDbContext>();
            await db.Database.ExecuteSqlRawAsync(trigger);
        }

        using var reject = await _client.PostAsJsonAsync($"{CommentsPath}/reject",
            new { items = AtFirstVersion(1, 2), reasonCode = "spam" });

        Assert.Equal(HttpStatusCode.InternalServerError, reject.StatusCode);
        var error = await reject.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains(expectedError, error.GetProperty("detail").GetString());
        Assert.Empty(await GetTrainingSamplesAsync());

        var published = await _client.GetFromJsonAsync<JsonElement>($"{CommentsPath}?status=Published");
        Assert.Equal(new[] { 2, 4, 1, 3 }, Ids(published));
        foreach (var (key, entry) in authorCaches)
            Assert.Equal(entry, await cache.GetAsync(key));
    }

    [Theory]
    [InlineData("""{"items":[],"reasonCode":"spam"}""")]
    [InlineData("""{"reasonCode":"spam"}""")]
    [InlineData("""{"items":[{"id":1,"version":1}]}""")]
    [InlineData("""{"items":[{"id":1,"version":1},{"id":2,"version":1}],"reasonCode":"unknown"}""")]
    [InlineData("""{"items":[{"id":1,"version":1}],"reasonCode":"other"}""")]
    [InlineData("""{"items":[{"id":1,"version":1}],"reasonCode":"other","note":"  "}""")]
    public async Task InvalidRejectLeavesPublishedCommentsUnchanged(string body)
    {
        using var response = await _client.PostAsync($"{CommentsPath}/reject",
            new StringContent(body, System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var page = await _client.GetFromJsonAsync<JsonElement>($"{CommentsPath}?status=Published");
        Assert.Equal(new[] { 2, 4, 1, 3 }, Ids(page));
        Assert.All(page.GetProperty("items").EnumerateArray(),
            item => Assert.Null(item.GetProperty("reasonCode").GetString()));
    }

    [Theory]
    [InlineData(100, HttpStatusCode.OK)]
    [InlineData(101, HttpStatusCode.BadRequest)]
    public async Task RejectAcceptsAtMostOneHundredComments(int count, HttpStatusCode expectedStatus)
    {
        using var response = await _client.PostAsJsonAsync($"{CommentsPath}/reject",
            new { items = AtFirstVersion(Enumerable.Range(1, count).ToArray()), reasonCode = "off-topic" });

        Assert.Equal(expectedStatus, response.StatusCode);
        var page = await _client.GetFromJsonAsync<JsonElement>($"{CommentsPath}?status=Rejected");
        Assert.Equal(count == 100 ? new[] { 2, 4, 1, 3 } : Array.Empty<int>(), Ids(page));
    }

    [Theory]
    [InlineData("reject", false, HttpStatusCode.Unauthorized)]
    [InlineData("reject", true, HttpStatusCode.Forbidden)]
    [InlineData("1/restore", false, HttpStatusCode.Unauthorized)]
    [InlineData("1/restore", true, HttpStatusCode.Forbidden)]
    public async Task ModerationRequiresAnAdmin(string action, bool signedIn, HttpStatusCode expectedStatus)
    {
        if (signedIn)
            _client.DefaultRequestHeaders.Add("X-Test-Roles", "organizer");
        else
            _client.DefaultRequestHeaders.Authorization = null;

        using var response = await _client.PostAsJsonAsync($"{CommentsPath}/{action}",
            new { items = AtFirstVersion(1), reasonCode = "spam", version = 1 });

        Assert.Equal(expectedStatus, response.StatusCode);
    }

    private static object[] AtFirstVersion(params int[] ids) =>
        ids.Select(id => (object)new { id, version = 1 }).ToArray();

    private async Task<List<TrainingSample>> GetTrainingSamplesAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<UserProfileDbContext>();
        return await db.TrainingSamples.OrderBy(sample => sample.comment_id).ToListAsync();
    }

    private static async Task AssertResult(HttpResponseMessage response, int[] changed, int[] skipped, int[] notFound)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(changed, ResultIds("changed"));
        Assert.Equal(skipped, ResultIds("skipped"));
        Assert.Equal(notFound, ResultIds("notFound"));

        IEnumerable<int> ResultIds(string key) =>
            result.GetProperty(key).EnumerateArray().Select(id => id.GetInt32());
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
