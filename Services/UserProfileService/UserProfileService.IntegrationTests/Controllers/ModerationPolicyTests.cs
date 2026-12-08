using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using DAL.Entities;
using DAL.EntityConfig;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using UserProfileService.IntegrationTests.Infrastructure;
using static UserProfileService.IntegrationTests.Infrastructure.ModerationPipeline;
using static UserProfileService.IntegrationTests.Infrastructure.ModerationPolicyRequests;

namespace UserProfileService.IntegrationTests.Controllers;

public class ModerationPolicyTests : IDisposable
{
    private const string HistoryUrl = $"{PolicyUrl}/history";
    private const string CommentsUrl = "/api/users/UserComment";
    private const string AdminCommentsUrl = "/api/users/admin/comments";
    private const string AuthorId = "1";
    private const string EventId = "6500000000000000000000ab";

    private readonly CustomWebApplicationFactory _factory = new();
    private readonly HttpClient _client;

    public ModerationPolicyTests()
    {
        _factory.InitializeDb();
        using var scope = _factory.Services.CreateScope();
        DatabaseSeeder.Seed(scope.ServiceProvider.GetRequiredService<UserProfileDbContext>());
        _client = _factory.CreateClient();
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [Fact]
    public async Task StartsWithTheSeededPolicyAndItsHistory()
    {
        using var response = await _client.GetAsync(PolicyUrl);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Headers.CacheControl!.NoStore.Should().BeTrue();
        var policy = await response.Content.ReadFromJsonAsync<JsonElement>();
        ShouldBe(policy, "Normal", 0.80m, 0.90m, 0.30m, autoReject: false, version: 1);
        policy.GetProperty("updatedBy").ValueKind.Should().Be(JsonValueKind.Null);
        policy.GetProperty("updatedAt").GetString().Should().EndWith("Z");

        var history = await History();
        history.GetProperty("totalCount").GetInt32().Should().Be(1);
        var initial = history.GetProperty("items")[0];
        ShouldBe(initial, "Normal", 0.80m, 0.90m, 0.30m, autoReject: false, version: 1);
        initial.GetProperty("reason").GetString().Should().Be("initial policy");
    }

    [Fact]
    public async Task SavingChangesThePolicyAndWritesHistory()
    {
        _client.DefaultRequestHeaders.Add("X-Test-Sub", "admin-7");

        using var response = await Put(new
        {
            mode = "Hold", reviewThreshold = 0.5, rejectThreshold = 1.0, hateReviewThreshold = 0.0,
            autoRejectEnabled = true, version = 1, reason = "  spam wave  "
        });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var saved = await response.Content.ReadFromJsonAsync<JsonElement>();
        ShouldBe(saved, "Hold", 0.5m, 1.0m, 0.0m, autoReject: true, version: 2);
        saved.GetProperty("updatedBy").GetString().Should().Be("admin-7");
        saved.GetProperty("updatedAt").GetDateTimeOffset()
            .Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
        var current = await _client.GetPolicyAsync();
        ShouldBe(current, "Hold", 0.5m, 1.0m, 0.0m, autoReject: true, version: 2);

        var history = await History();
        history.GetProperty("totalCount").GetInt32().Should().Be(2);
        var latest = history.GetProperty("items")[0];
        ShouldBe(latest, "Hold", 0.5m, 1.0m, 0.0m, autoReject: true, version: 2);
        latest.GetProperty("changedBy").GetString().Should().Be("admin-7");
        latest.GetProperty("changedAt").GetString().Should().Be(current.GetProperty("updatedAt").GetString());
        latest.GetProperty("reason").GetString().Should().Be("spam wave");
        history.GetProperty("items")[1].GetProperty("version").GetInt32().Should().Be(1);

        var log = _factory.PolicyLogs.Entries.Should().ContainSingle().Subject;
        log.Properties["AdminId"].Should().Be("admin-7");
        log.Properties["PolicyVersion"].Should().Be(2);
        log.Properties["Reason"].Should().Be("spam wave");
    }

    [Fact]
    public async Task HistoryIsPagedNewestFirst()
    {
        await _client.ChangePolicyAsync(review: 0.70m, reason: "second");
        await _client.ChangePolicyAsync(review: 0.60m, reason: "third");

        var page = await History("?page=2&pageSize=2");

        page.GetProperty("totalCount").GetInt32().Should().Be(3);
        page.GetProperty("page").GetInt32().Should().Be(2);
        page.GetProperty("pageSize").GetInt32().Should().Be(2);
        page.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("version").GetInt32())
            .Should().Equal(1);
        (await History("?pageSize=2")).GetProperty("items").EnumerateArray()
            .Select(item => item.GetProperty("reason").GetString())
            .Should().Equal("third", "second");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public async Task StaleVersionIsAConflictThatChangesNothing(int version)
    {
        await _client.ChangePolicyAsync(review: 0.70m);

        using var response = await Put(Body(mode: "Bypass", version: version));

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var current = await response.Content.ReadFromJsonAsync<JsonElement>();
        ShouldBe(current, "Normal", 0.70m, 0.90m, 0.30m, autoReject: false, version: 2);
        ShouldBe(await _client.GetPolicyAsync(), "Normal", 0.70m, 0.90m, 0.30m, autoReject: false, version: 2);
        (await History()).GetProperty("totalCount").GetInt32().Should().Be(2);
        _factory.PolicyLogs.Entries.Should().ContainSingle();
    }

    [Theory]
    [InlineData("mode", "null", "Mode")]
    [InlineData("mode", "\"Off\"", "Mode")]
    [InlineData("mode", "\"1\"", "Mode")]
    [InlineData("mode", "\"hold\"", "Mode")]
    [InlineData("reviewThreshold", "null", "ReviewThreshold")]
    [InlineData("rejectThreshold", "null", "RejectThreshold")]
    [InlineData("hateReviewThreshold", "null", "HateReviewThreshold")]
    [InlineData("autoRejectEnabled", "null", "AutoRejectEnabled")]
    [InlineData("version", "null", "Version")]
    [InlineData("reason", "null", "Reason")]
    [InlineData("reason", "\"\"", "Reason")]
    [InlineData("reason", "\"   \"", "Reason")]
    [InlineData("reviewThreshold", "-0.01", "ReviewThreshold")]
    [InlineData("reviewThreshold", "1.01", "ReviewThreshold")]
    [InlineData("rejectThreshold", "-0.01", "RejectThreshold")]
    [InlineData("rejectThreshold", "1.01", "RejectThreshold")]
    [InlineData("hateReviewThreshold", "-0.01", "HateReviewThreshold")]
    [InlineData("hateReviewThreshold", "1.01", "HateReviewThreshold")]
    [InlineData("reviewThreshold", "0.90", "ReviewThreshold")]
    [InlineData("reviewThreshold", "0.95", "ReviewThreshold")]
    [InlineData("hateReviewThreshold", "0.80", "HateReviewThreshold")]
    [InlineData("hateReviewThreshold", "0.85", "HateReviewThreshold")]
    public async Task InvalidFieldIsRefusedWithAFieldError(string field, string json, string errorKey)
    {
        var body = JsonSerializer.SerializeToNode(Body())!.AsObject();
        body[field] = JsonNode.Parse(json);

        using var response = await Put(body);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("errors").EnumerateObject().Select(error => error.Name)
            .Should().Contain(errorKey);
        (await _client.GetPolicyAsync()).GetProperty("version").GetInt32().Should().Be(1);
        (await History()).GetProperty("totalCount").GetInt32().Should().Be(1);
    }

    [Theory]
    [InlineData("id = 2")]
    [InlineData("review_threshold = -0.1, hate_review_threshold = -0.2")]
    [InlineData("reject_threshold = 1.1")]
    [InlineData("hate_review_threshold = -0.1")]
    [InlineData("review_threshold = 0.90")]
    [InlineData("hate_review_threshold = 0.80")]
    public async Task TheDatabaseRefusesAnInvalidPolicy(string assignment)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<UserProfileDbContext>();

        var update = () => db.Database.ExecuteSqlRawAsync($"UPDATE moderation_policy SET {assignment}");

        (await update.Should().ThrowAsync<SqliteException>()).Which.Message.Should().Contain("CHECK constraint");
    }

    [Theory]
    [InlineData("GET", "", null, HttpStatusCode.Unauthorized)]
    [InlineData("PUT", "", null, HttpStatusCode.Unauthorized)]
    [InlineData("GET", "/history", null, HttpStatusCode.Unauthorized)]
    [InlineData("GET", "", "user", HttpStatusCode.Forbidden)]
    [InlineData("PUT", "", "organizer", HttpStatusCode.Forbidden)]
    [InlineData("GET", "/history", "user", HttpStatusCode.Forbidden)]
    public async Task OnlyAdminsReachThePolicy(string method, string path, string? role, HttpStatusCode expected)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), PolicyUrl + path);
        if (method == "PUT")
            request.Content = JsonContent.Create(Body(mode: "Bypass"));
        using var anonymous = _factory.CreateClient();
        anonymous.DefaultRequestHeaders.Authorization = null;
        if (role is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue(TestAuthHandler.SchemeName);
            request.Headers.Add("X-Test-Roles", role);
        }

        using var response = await anonymous.SendAsync(request);

        response.StatusCode.Should().Be(expected);
        (await _client.GetPolicyAsync()).GetProperty("version").GetInt32().Should().Be(1);
    }

    [Theory]
    [InlineData("?page=0")]
    [InlineData("?pageSize=0")]
    [InlineData("?pageSize=101")]
    public async Task HistoryRefusesAnInvalidPage(string query)
    {
        using var response = await _client.GetAsync(HistoryUrl + query);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task ThresholdChangeAppliesToTheNextResultOnly()
    {
        var judged = await CreateComment("Judged first");
        var waiting = await CreateComment("Still waiting");
        var waitingRequest = await _factory.RequestForAsync(waiting);
        await _factory.DeliverResultAsync(Scored(await _factory.RequestForAsync(judged), 0.1, 0.4, 0.5, "offensive"));

        await _client.ChangePolicyAsync(review: 0.50m);
        await _factory.DeliverResultAsync(Scored(waitingRequest, 0.1, 0.4, 0.5, "offensive"));

        var first = await StoredComment(judged);
        first.status.Should().Be(CommentStatus.Published);
        first.policy_version.Should().Be(1);
        var second = await StoredComment(waiting);
        second.status.Should().Be(CommentStatus.InReview);
        second.policy_version.Should().Be(2);
    }

    [Theory]
    [InlineData(0.10, 0.50, "InReview")]
    [InlineData(0.0999999, 0.50, "Published")]
    public async Task HateReviewThresholdComesFromThePolicy(double hate, double neither, string expected)
    {
        await _client.ChangePolicyAsync(hateReview: 0.10m);
        var id = await CreateComment("Borderline");

        await _factory.DeliverResultAsync(
            Scored(await _factory.RequestForAsync(id), hate, 1 - neither - hate, neither, "neither"));

        (await StoredComment(id)).status.ToString().Should().Be(expected);
    }

    [Theory]
    [InlineData(0.40, "Rejected")]
    [InlineData(0.4000001, "InReview")]
    public async Task RejectThresholdComesFromThePolicy(double neither, string expected)
    {
        await _client.ChangePolicyAsync(review: 0.50m, reject: 0.60m, autoReject: true);
        var id = await CreateComment("Borderline");

        await _factory.DeliverResultAsync(
            Scored(await _factory.RequestForAsync(id), 0.0, 1 - neither, neither, "offensive"));

        (await StoredComment(id)).status.ToString().Should().Be(expected);
    }

    [Fact]
    public async Task BypassPublishesANewCommentWithoutAskingTheModel()
    {
        await _client.ChangePolicyAsync(mode: "Bypass");

        var created = await Create("Straight through");

        created.GetProperty("status").GetString().Should().Be("Published");
        created.GetProperty("awaiting_since").ValueKind.Should().Be(JsonValueKind.Null);
        var comment = await StoredComment(Id(created));
        comment.status.Should().Be(CommentStatus.Published);
        comment.policy_version.Should().Be(2);
        ShouldBeUnjudged(comment);
        (await Outbox()).Should().BeEmpty();
        (await PublicComments()).Should().Equal("Straight through");
    }

    [Fact]
    public async Task HoldKeepsANewCommentPendingAndShowsItsAuthorTheWait()
    {
        await _client.ChangePolicyAsync(mode: "Hold");

        var created = await Create("Wait here");

        created.GetProperty("status").GetString().Should().Be("AwaitingReview");
        var since = created.GetProperty("awaiting_since").GetDateTimeOffset();
        since.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
        var comment = await StoredComment(Id(created));
        comment.status.Should().Be(CommentStatus.Pending);
        comment.policy_version.Should().BeNull();
        ShouldBeUnjudged(comment);
        (await Outbox()).Should().BeEmpty();
        var own = (await Mine()).Should().ContainSingle().Subject;
        own.GetProperty("status").GetString().Should().Be("AwaitingReview");
        own.GetProperty("awaiting_since").GetDateTimeOffset().Should().BeCloseTo(since, TimeSpan.FromSeconds(1));
        own.GetProperty("awaiting_since").GetString().Should().EndWith("Z");
        (await PublicComments()).Should().BeEmpty();
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(10, 1)]
    public async Task HeldCommentIsOverdueOnlyAfterWaitingLongEnough(int waitedMinutes, int overdue)
    {
        await _client.ChangePolicyAsync(mode: "Hold");
        await CreateComment("Wait here");
        await Query(db => db.UserComments.ExecuteUpdateAsync(setters => setters
            .SetProperty(comment => comment.held_at, DateTime.UtcNow.AddMinutes(-waitedMinutes))));

        using var response = await _client.GetAsync("/api/users/admin/overview-counts");

        var counts = await response.Content.ReadFromJsonAsync<JsonElement>();
        counts.GetProperty("overduePendingComments").GetInt64().Should().Be(overdue);
    }

    [Fact]
    public async Task RetrySendsAHeldCommentToTheModelWhileStillInHold()
    {
        await _client.ChangePolicyAsync(mode: "Hold");
        var id = await CreateComment("Wait here");

        await Retry(id);

        var request = await _factory.RequestForAsync(id);
        request.Body.GetProperty("text").GetString().Should().Be("Wait here");
        await _factory.DeliverResultAsync(Scored(request, 0.0, 0.0, 1.0));
        var comment = await StoredComment(id);
        comment.status.Should().Be(CommentStatus.Published);
        comment.policy_version.Should().Be(2);
    }

    [Fact]
    public async Task RetrySendsToTheModelInBypassToo()
    {
        await _client.ChangePolicyAsync(mode: "Hold");
        var id = await CreateComment("Wait here");
        await _client.ChangePolicyAsync(mode: "Bypass");

        await Retry(id);

        (await StoredComment(id)).status.Should().Be(CommentStatus.Pending);
        (await _factory.RequestForAsync(id)).CommentId.Should().Be(id);
    }

    [Fact]
    public async Task ReleasePublishesAHeldComment()
    {
        await _client.ChangePolicyAsync(mode: "Hold");
        var id = await CreateComment("Wait here");

        using var response = await _client.PostAsJsonAsync($"{AdminCommentsUrl}/release",
            new { items = new[] { new { id, version = 1 } } });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await StoredComment(id)).status.Should().Be(CommentStatus.Published);
        (await PublicComments()).Should().Equal("Wait here");
        (await Outbox()).Should().BeEmpty();
    }

    [Theory]
    [InlineData("Bypass")]
    [InlineData("Hold")]
    public async Task ModeChangeLeavesPendingCommentsAloneAndTheirResultsStillApply(string mode)
    {
        var id = await CreateComment("Already on its way");
        var request = await _factory.RequestForAsync(id);
        var before = await StoredComment(id);

        await _client.ChangePolicyAsync(mode: mode, review: 0.50m);

        (await StoredComment(id)).Should().BeEquivalentTo(before, options => options.Excluding(c => c.user));
        await _factory.DeliverResultAsync(Scored(request, 0.1, 0.4, 0.5, "offensive"));
        var comment = await StoredComment(id);
        comment.status.Should().Be(CommentStatus.InReview);
        comment.policy_version.Should().Be(2);
    }

    [Fact]
    public async Task SwitchingBackToNormalLeavesHeldCommentsWaiting()
    {
        await _client.ChangePolicyAsync(mode: "Hold");
        var id = await CreateComment("Wait here");

        await _client.ChangePolicyAsync(mode: "Normal");

        (await StoredComment(id)).status.Should().Be(CommentStatus.Pending);
        (await Outbox()).Should().BeEmpty();
    }

    [Fact]
    public async Task TextEditInBypassPublishesAndSupersedesTheAttempt()
    {
        var id = await CreateComment("First wording");
        var request = await _factory.RequestForAsync(id);
        await _client.ChangePolicyAsync(mode: "Bypass");

        await Edit(id, "Second wording");

        var comment = await StoredComment(id);
        comment.status.Should().Be(CommentStatus.Published);
        comment.version.Should().Be(2);
        comment.policy_version.Should().Be(2);
        ShouldBeUnjudged(comment);
        (await Outbox()).Should().ContainSingle();
        (await PublicComments()).Should().Equal("Second wording");

        await _factory.DeliverResultAsync(Scored(request, 0.0, 1.0, 0.0, "offensive"));
        (await StoredComment(id)).status.Should().Be(CommentStatus.Published);
    }

    [Fact]
    public async Task TextEditInHoldWaitsWithoutARequest()
    {
        var id = await CreateComment("First wording");
        var request = await _factory.RequestForAsync(id);
        await _factory.DeliverResultAsync(Scored(request, 0.0, 0.0, 1.0));
        await _client.ChangePolicyAsync(mode: "Hold");

        await Edit(id, "Second wording");

        var comment = await StoredComment(id);
        comment.status.Should().Be(CommentStatus.Pending);
        comment.version.Should().Be(2);
        comment.policy_version.Should().BeNull();
        ShouldBeUnjudged(comment);
        (await Outbox()).Should().ContainSingle();
        (await Mine()).Single().GetProperty("awaiting_since").GetDateTimeOffset()
            .Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
        (await PublicComments()).Should().BeEmpty();
    }

    [Fact]
    public async Task TextEditAfterHoldEndsIsScoredAgain()
    {
        await _client.ChangePolicyAsync(mode: "Hold");
        var id = await CreateComment("First wording");
        await _client.ChangePolicyAsync(mode: "Normal");

        await Edit(id, "Second wording");

        var request = await _factory.RequestForAsync(id);
        request.Body.GetProperty("text").GetString().Should().Be("Second wording");
        var comment = await StoredComment(id);
        comment.status.Should().Be(CommentStatus.Pending);
        comment.held_at.Should().BeNull();
    }

    [Theory]
    [InlineData("Hold")]
    [InlineData("Bypass")]
    public async Task RetryLandingDuringAnEditOfAHeldCommentIsSuperseded(string mode)
    {
        await _client.ChangePolicyAsync(mode: "Hold");
        var id = await CreateComment("First wording");
        await _client.ChangePolicyAsync(mode: mode);
        _factory.Interleaved.BeforeNextTransaction(() => Retry(id));

        await Edit(id, "Second wording");

        var comment = await StoredComment(id);
        comment.comment.Should().Be("Second wording");
        comment.current_moderation_attempt_id.Should().BeNull();
    }

    [Theory]
    [InlineData("Normal")]
    [InlineData("Bypass")]
    [InlineData("Hold")]
    public async Task RatingOnlyEditKeepsTheModerationStateInEveryMode(string mode)
    {
        var id = await CreateComment("Same words");
        await _factory.DeliverResultAsync(
            Scored(await _factory.RequestForAsync(id), 0.0, 1.0, 0.0, "offensive"));
        await _client.ChangePolicyAsync(mode: mode);
        var before = await StoredComment(id);

        await Edit(id, "Same words", rating: 5);

        var after = await StoredComment(id);
        after.rating.Should().Be(5);
        after.Should().BeEquivalentTo(before, options => options
            .Excluding(comment => comment.rating)
            .Excluding(comment => comment.is_changed)
            .Excluding(comment => comment.user));
        (await Outbox()).Should().ContainSingle();
    }

    private static int Id(JsonElement comment) => comment.GetProperty("id").GetInt32();

    private static void ShouldBeUnjudged(UserComment comment)
    {
        comment.current_moderation_attempt_id.Should().BeNull();
        comment.decision_source.Should().BeNull();
        comment.decision_at.Should().BeNull();
        comment.toxicity_score.Should().BeNull();
        comment.hate_probability.Should().BeNull();
        comment.offensive_probability.Should().BeNull();
        comment.neither_probability.Should().BeNull();
        comment.model_label.Should().BeNull();
        comment.model_version.Should().BeNull();
        comment.judged_at.Should().BeNull();
    }

    private async Task Edit(int id, string text, int rating = 3)
    {
        using var request = AsAuthor(HttpMethod.Put, $"{CommentsUrl}/{id}");
        request.Content = JsonContent.Create(new { comment = text, rating });
        using var response = await _client.SendAsync(request);
        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    private async Task Retry(int id)
    {
        using var response = await _client.PostAsJsonAsync($"{AdminCommentsUrl}/retry", new { ids = new[] { id } });
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private async Task<List<JsonElement>> Mine()
    {
        using var request = AsAuthor(HttpMethod.Get, $"{CommentsUrl}/mine?eventId={EventId}");
        using var response = await _client.SendAsync(request);
        return (await response.Content.ReadFromJsonAsync<List<JsonElement>>())!;
    }

    private async Task<List<string>> PublicComments()
    {
        var comments = await _client.GetFromJsonAsync<List<JsonElement>>($"{CommentsUrl}/ByEventId/{EventId}");
        return comments!.Select(comment => comment.GetProperty("comment").GetString()!).ToList();
    }

    private Task<List<ModerationOutboxMessage>> Outbox() =>
        Query(db => db.ModerationOutbox.AsNoTracking().OrderBy(row => row.id).ToListAsync());

    private async Task<int> CreateComment(string text) => Id(await Create(text));

    private async Task<JsonElement> Create(string text)
    {
        using var request = AsAuthor(HttpMethod.Post, CommentsUrl);
        request.Content = JsonContent.Create(new { event_id = EventId, comment = text, rating = 3 });
        using var response = await _client.SendAsync(request);
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static HttpRequestMessage AsAuthor(HttpMethod method, string url)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue(TestAuthHandler.SchemeName);
        request.Headers.Add("X-Test-Sub", AuthorId);
        request.Headers.Add("X-Test-Roles", "user");
        return request;
    }

    private async Task<T> Query<T>(Func<UserProfileDbContext, Task<T>> query)
    {
        using var scope = _factory.Services.CreateScope();
        return await query(scope.ServiceProvider.GetRequiredService<UserProfileDbContext>());
    }

    private Task<UserComment> StoredComment(int id) =>
        Query(db => db.UserComments.AsNoTracking().SingleAsync(comment => comment.id == id));

    private static object Body(string mode = "Normal", int version = 1) => new
    {
        mode, reviewThreshold = 0.8, rejectThreshold = 0.9, hateReviewThreshold = 0.3,
        autoRejectEnabled = false, version, reason = "because"
    };

    private static void ShouldBe(JsonElement policy, string mode, decimal review, decimal reject,
        decimal hateReview, bool autoReject, int version)
    {
        policy.GetProperty("mode").GetString().Should().Be(mode);
        policy.GetProperty("reviewThreshold").GetDecimal().Should().Be(review);
        policy.GetProperty("rejectThreshold").GetDecimal().Should().Be(reject);
        policy.GetProperty("hateReviewThreshold").GetDecimal().Should().Be(hateReview);
        policy.GetProperty("autoRejectEnabled").GetBoolean().Should().Be(autoReject);
        policy.GetProperty("version").GetInt32().Should().Be(version);
    }

    private async Task<HttpResponseMessage> Put(object body) => await _client.PutAsJsonAsync(PolicyUrl, body);

    private async Task<JsonElement> History(string query = "")
    {
        using var response = await _client.GetAsync(HistoryUrl + query);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
