using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using DAL.Entities;
using DAL.EntityConfig;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using UserProfileService.IntegrationTests.Infrastructure;

namespace UserProfileService.IntegrationTests.Controllers;

public class RecoveryActionsTests : IDisposable
{
    private const string CommentsUrl = "/api/users/UserComment";
    private const string AdminUrl = "/api/users/admin/comments";
    private const string AuthorId = "1";
    private const string EventId = "6500000000000000000000ab";

    private readonly CustomWebApplicationFactory _factory = new();
    private readonly HttpClient _client;

    public RecoveryActionsTests()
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
    public async Task RetryWritesOneNewRequestPerPendingCommentAtTheSameVersion()
    {
        var first = await PendingComment("First words");
        var second = await PendingComment("Second words");
        await EditAsAuthor(second, "Second words again");
        var before = new[] { await _factory.RequestForAsync(first), await _factory.RequestForAsync(second) };
        var sentBefore = _factory.Moderation.Sent.Count;
        _client.DefaultRequestHeaders.Add("X-Test-Sub", "admin-7");

        using var response = await Retry(second, first, first);

        await AssertResult(response, changed: [first, second]);
        await _factory.SendPendingRequestsAsync();
        var sent = _factory.Moderation.Sent.Skip(sentBefore).ToArray();
        sent.Select(request => request.CommentId).Should().Equal(first, second);
        foreach (var (old, request) in before.Zip(sent))
        {
            Attempt(request).Should().NotBe(Attempt(old));
            request.CorrelationId.Should().NotBe(old.CorrelationId);
            request.MessageId.Should().NotBe(old.MessageId);
            Version(request).Should().Be(Version(old));
            request.Body.GetProperty("text").GetString().Should().Be(old.Body.GetProperty("text").GetString());
            var comment = await StoredComment(request.CommentId);
            comment.status.Should().Be(CommentStatus.Pending);
            comment.version.Should().Be(Version(old));
            comment.current_moderation_attempt_id.Should().Be(Attempt(request));
        }

        var log = _factory.AdminCommentLogs.Entries.Should().ContainSingle().Subject;
        log.Properties["Action"].Should().Be("Retry");
        log.Properties["AdminId"].Should().Be("admin-7");
        log.Properties["@Changed"].As<IEnumerable<int>>().Should().Equal(first, second);
    }

    [Fact]
    public async Task OnlyTheRetriedAttemptCanChangeTheComment()
    {
        var id = await PendingComment("Words");
        var old = await _factory.RequestForAsync(id);
        using var retry = await Retry(id);
        var latest = await _factory.RequestForAsync(id);

        await _factory.DeliverResultAsync(ModerationPipeline.Scored(old, 0.9, 0.09, 0.01, "hate"));

        (await StoredComment(id)).status.Should().Be(CommentStatus.Pending);
        var ignored = await LastResult();
        ignored.applied.Should().BeFalse();
        ignored.ignore_reason.Should().Be(ResultIgnoreReason.StaleAttempt);

        await _factory.DeliverResultAsync(ModerationPipeline.Scored(latest, 0.001, 0.002, 0.997));

        (await StoredComment(id)).status.Should().Be(CommentStatus.Published);
        (await LastResult()).applied.Should().BeTrue();
    }

    [Fact]
    public async Task ReleasePublishesAsTheCallingAdminsDecisionWithoutASample()
    {
        var id = await PendingComment("Never scored");
        (await VisibleToOthers()).Should().NotContain(id);
        _client.DefaultRequestHeaders.Add("X-Test-Sub", "admin-7");

        using var response = await Release((id, 1));

        await AssertResult(response, changed: [id]);
        var comment = await StoredComment(id);
        comment.status.Should().Be(CommentStatus.Published);
        comment.decision_source.Should().Be(CommentDecisionSource.Admin);
        comment.decision_actor_id.Should().Be("admin-7");
        comment.decision_at.Should().NotBeNull();
        comment.decision_reason_code.Should().BeNull();
        comment.current_moderation_attempt_id.Should().BeNull();
        comment.toxicity_score.Should().BeNull();
        (await Samples()).Should().BeEmpty();
        (await VisibleToOthers()).Should().Contain(id);

        var log = _factory.AdminCommentLogs.Entries.Should().ContainSingle().Subject;
        log.Properties["Action"].Should().Be("Release");
        log.Properties["AdminId"].Should().Be("admin-7");
        log.Properties["ReasonCode"].Should().BeNull();
    }

    [Fact]
    public async Task LateResultForAReleasedCommentIsRecordedAsIgnored()
    {
        var id = await PendingComment("Never scored");
        var request = await _factory.RequestForAsync(id);
        using var release = await Release((id, 1));

        await _factory.DeliverResultAsync(ModerationPipeline.Scored(request, 0.9, 0.09, 0.01, "hate"));

        var comment = await StoredComment(id);
        comment.status.Should().Be(CommentStatus.Published);
        comment.decision_source.Should().Be(CommentDecisionSource.Admin);
        comment.model_label.Should().BeNull();
        var late = await LastResult();
        late.applied.Should().BeFalse();
        late.ignore_reason.Should().Be(ResultIgnoreReason.StaleAttempt);
    }

    [Fact]
    public async Task ReleaseAfterAnAuthorEditIsReportedStaleAndChangesNothing()
    {
        var id = await PendingComment("What the admin saw");
        await EditAsAuthor(id, "Something else entirely");
        var before = await StoredComment(id);

        using var response = await Release((id, 1));

        await AssertResult(response, stale: [id]);
        (await StoredComment(id)).Should().BeEquivalentTo(before, options => options.Excluding(c => c.user));
        (await Samples()).Should().BeEmpty();
        (await VisibleToOthers()).Should().NotContain(id);

        using var reviewed = await Release((id, 2));
        await AssertResult(reviewed, changed: [id]);
    }

    [Theory]
    [InlineData("retry")]
    [InlineData("release")]
    public async Task OnlyPendingCommentsAreRecovered(string action)
    {
        var pending = await PendingComment("Waiting");
        var inReview = await StoredAs(CommentStatus.InReview);
        var published = await StoredAs(CommentStatus.Published);
        var rejected = await StoredAs(CommentStatus.Rejected);
        var untouched = new[] { await StoredComment(inReview), await StoredComment(published), await StoredComment(rejected) };
        await _factory.SendPendingRequestsAsync();
        var sentBefore = _factory.Moderation.Sent.Count;
        int[] ids = [pending, inReview, published, rejected, 999];

        using var response = await Recover(action, ids);

        await AssertResult(response, changed: [pending], skipped: [inReview, published, rejected], notFound: [999]);
        foreach (var before in untouched)
            (await StoredComment(before.id)).Should().BeEquivalentTo(before, options => options.Excluding(c => c.user));
        await _factory.SendPendingRequestsAsync();
        _factory.Moderation.Sent.Skip(sentBefore).Select(request => request.CommentId)
            .Should().Equal(action == "retry" ? [pending] : []);
        (await Samples()).Should().BeEmpty();
    }

    [Theory]
    [InlineData("retry")]
    [InlineData("release")]
    public async Task RecoveryClearsTheAuthorsCachedComments(string action)
    {
        var id = await PendingComment("Waiting");
        var cache = _factory.Services.GetRequiredService<IDistributedCache>();
        await VisibleToOthers();
        (await cache.GetAsync($"userComments_userId:{AuthorId}")).Should().NotBeNull();

        using var response = await Recover(action, id);

        (await cache.GetAsync($"userComments_userId:{AuthorId}")).Should().BeNull();
    }

    [Theory]
    [InlineData("retry", 0, HttpStatusCode.BadRequest)]
    [InlineData("retry", 100, HttpStatusCode.OK)]
    [InlineData("retry", 101, HttpStatusCode.BadRequest)]
    [InlineData("release", 0, HttpStatusCode.BadRequest)]
    [InlineData("release", 100, HttpStatusCode.OK)]
    [InlineData("release", 101, HttpStatusCode.BadRequest)]
    public async Task RecoveryTakesOneToOneHundredComments(string action, int count, HttpStatusCode expected)
    {
        using var response = await Recover(action, Enumerable.Range(1000, count).ToArray());

        response.StatusCode.Should().Be(expected);
    }

    [Theory]
    [InlineData("retry", "{}")]
    [InlineData("release", "{}")]
    [InlineData("release", """{"items":[null]}""")]
    [InlineData("release", """{"items":[{"id":1}]}""")]
    [InlineData("release", """{"ids":[1]}""")]
    public async Task MalformedRecoveryRequestIsRejected(string action, string body)
    {
        using var response = await _client.PostAsync($"{AdminUrl}/{action}",
            new StringContent(body, Encoding.UTF8, "application/json"));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData("retry", false, HttpStatusCode.Unauthorized)]
    [InlineData("retry", true, HttpStatusCode.Forbidden)]
    [InlineData("release", false, HttpStatusCode.Unauthorized)]
    [InlineData("release", true, HttpStatusCode.Forbidden)]
    public async Task RecoveryRequiresAnAdmin(string action, bool signedIn, HttpStatusCode expected)
    {
        var id = await PendingComment("Waiting");
        var before = await StoredComment(id);
        if (signedIn)
            _client.DefaultRequestHeaders.Add("X-Test-Roles", "organizer");
        else
            _client.DefaultRequestHeaders.Authorization = null;

        using var response = await Recover(action, id);

        response.StatusCode.Should().Be(expected);
        (await StoredComment(id)).Should().BeEquivalentTo(before, options => options.Excluding(c => c.user));
    }

    private static Guid Attempt(SentModerationRequest request) =>
        request.Body.GetProperty("moderation_attempt_id").GetGuid();

    private static int Version(SentModerationRequest request) =>
        request.Body.GetProperty("comment_version").GetInt32();

    private async Task<int> PendingComment(string text)
    {
        using var create = new HttpRequestMessage(HttpMethod.Post, CommentsUrl);
        create.Headers.Add("X-Test-Sub", AuthorId);
        create.Content = JsonContent.Create(new { event_id = EventId, comment = text, rating = 4 });
        using var response = await _client.SendAsync(create);
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
    }

    private async Task EditAsAuthor(int id, string text)
    {
        using var edit = new HttpRequestMessage(HttpMethod.Put, $"{CommentsUrl}/{id}");
        edit.Headers.Add("X-Test-Sub", AuthorId);
        edit.Content = JsonContent.Create(new { comment = text, rating = 4 });
        using var response = await _client.SendAsync(edit);
        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    private Task<HttpResponseMessage> Retry(params int[] ids) =>
        _client.PostAsJsonAsync($"{AdminUrl}/retry", new { ids });

    private Task<HttpResponseMessage> Release(params (int Id, int Version)[] items) =>
        _client.PostAsJsonAsync($"{AdminUrl}/release",
            new { items = items.Select(item => new { id = item.Id, version = item.Version }) });

    // every comment these ids name is still at its first version
    private Task<HttpResponseMessage> Recover(string action, params int[] ids) =>
        action == "retry" ? Retry(ids) : Release(ids.Select(id => (id, 1)).ToArray());

    private Task<int> StoredAs(CommentStatus status) => Query(async db =>
    {
        var comment = new UserComment
        {
            user_id = AuthorId, event_id = EventId, comment = status.ToString(), rating = 3, status = status
        };
        db.UserComments.Add(comment);
        await db.SaveChangesAsync();
        return comment.id;
    });

    private Task<List<TrainingSample>> Samples() =>
        Query(db => db.TrainingSamples.AsNoTracking().ToListAsync());

    private async Task<int[]> VisibleToOthers()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{CommentsUrl}/ByUserId/{AuthorId}");
        request.Headers.Authorization = new AuthenticationHeaderValue(TestAuthHandler.SchemeName);
        request.Headers.Add("X-Test-Sub", "2");
        request.Headers.Add("X-Test-Roles", "user");
        using var client = _factory.CreateDefaultClient();
        using var response = await client.SendAsync(request);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var comments = await response.Content.ReadFromJsonAsync<List<JsonElement>>();
        return comments!.Select(comment => comment.GetProperty("id").GetInt32()).ToArray();
    }

    private static async Task AssertResult(HttpResponseMessage response, int[]? changed = null,
        int[]? skipped = null, int[]? notFound = null, int[]? stale = null)
    {
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        Ids("changed").Should().Equal(changed ?? []);
        Ids("skipped").Should().Equal(skipped ?? []);
        Ids("notFound").Should().Equal(notFound ?? []);
        Ids("stale").Should().Equal(stale ?? []);

        IEnumerable<int> Ids(string key) => result.GetProperty(key).EnumerateArray().Select(id => id.GetInt32());
    }

    private async Task<T> Query<T>(Func<UserProfileDbContext, Task<T>> query)
    {
        using var scope = _factory.Services.CreateScope();
        return await query(scope.ServiceProvider.GetRequiredService<UserProfileDbContext>());
    }

    private Task<UserComment> StoredComment(int id) =>
        Query(db => db.UserComments.AsNoTracking().SingleAsync(comment => comment.id == id));

    private Task<ModerationResult> LastResult() =>
        Query(db => db.ModerationResults.AsNoTracking().OrderBy(row => row.id).LastAsync());
}
