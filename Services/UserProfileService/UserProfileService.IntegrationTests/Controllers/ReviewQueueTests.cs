using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using DAL.Entities;
using DAL.EntityConfig;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using UserProfileService.IntegrationTests.Infrastructure;

namespace UserProfileService.IntegrationTests.Controllers;

public class ReviewQueueTests : IDisposable
{
    private const string CommentsUrl = "/api/users/UserComment";
    private const string AdminUrl = "/api/users/admin/comments";
    private const string AuthorId = "1";
    private const string EventId = "6500000000000000000000ab";
    private const int InReview = 1;
    private const int Published = 2;
    private const int Pending = 3;
    private const int Rejected = 4;

    private readonly CustomWebApplicationFactory _factory = new();
    private readonly HttpClient _client;

    public ReviewQueueTests()
    {
        _factory.InitializeDb();
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<UserProfileDbContext>();
        DatabaseSeeder.Seed(db);
        db.UserComments.AddRange(
            Comment(InReview, CommentStatus.InReview, "Held by the model"),
            Comment(Published, CommentStatus.Published, "Already public"),
            Comment(Pending, CommentStatus.Pending, "Waiting for a score"),
            Comment(Rejected, CommentStatus.Rejected, "Taken down"));
        db.SaveChanges();
        _client = _factory.CreateClient();
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [Fact]
    public async Task ApprovePublishesAnInReviewCommentAsTheCallingAdminsDecision()
    {
        (await VisibleToOthers($"{CommentsUrl}/ByUserId/{AuthorId}")).Should().Equal(Published);
        _client.DefaultRequestHeaders.Add("X-Test-Sub", "admin-7");

        using var response = await Approve(InReview);

        await AssertResult(response, changed: [InReview], skipped: [], notFound: []);
        var comment = await StoredComment(InReview);
        comment.status.Should().Be(CommentStatus.Published);
        comment.decision_source.Should().Be(CommentDecisionSource.Admin);
        comment.decision_actor_id.Should().Be("admin-7");
        comment.decision_at.Should().NotBeNull();
        comment.decision_reason_code.Should().BeNull();
        comment.decision_note.Should().BeNull();

        var sample = (await Samples()).Should().ContainSingle().Subject;
        sample.comment_id.Should().Be(InReview);
        sample.text.Should().Be("Held by the model");
        sample.decision.Should().Be(TrainingSampleDecision.Published);
        sample.label_source.Should().Be(LabelSource.Admin);
        sample.reason_code.Should().BeNull();

        (await VisibleToOthers($"{CommentsUrl}/ByUserId/{AuthorId}")).Should().BeEquivalentTo(new[] { InReview, Published });
        (await VisibleToOthers($"{CommentsUrl}/ByEventId/{EventId}")).Should().Contain(InReview);

        var log = _factory.AdminCommentLogs.Entries.Should().ContainSingle().Subject;
        log.Properties["Action"].Should().Be("Approve");
        log.Properties["AdminId"].Should().Be("admin-7");
    }

    [Fact]
    public async Task ApproveSkipsEveryOtherStatusAndReportsMissingIds()
    {
        using var response = await Approve(99, Rejected, Pending, Published, InReview, InReview);

        await AssertResult(response, changed: [InReview], skipped: [Published, Pending, Rejected], notFound: [99]);
        (await StoredComment(Published)).decision_source.Should().BeNull();
        (await StoredComment(Pending)).status.Should().Be(CommentStatus.Pending);
        (await StoredComment(Rejected)).status.Should().Be(CommentStatus.Rejected);
        (await Samples()).Select(sample => sample.comment_id).Should().Equal(InReview);
    }

    [Theory]
    [InlineData(0, HttpStatusCode.BadRequest)]
    [InlineData(100, HttpStatusCode.OK)]
    [InlineData(101, HttpStatusCode.BadRequest)]
    public async Task ApproveTakesOneToOneHundredIds(int count, HttpStatusCode expected)
    {
        using var response = await Approve(Enumerable.Range(1, count).ToArray());

        response.StatusCode.Should().Be(expected);
        (await StoredComment(InReview)).status.Should()
            .Be(expected == HttpStatusCode.OK ? CommentStatus.Published : CommentStatus.InReview);
    }

    [Theory]
    [InlineData(false, HttpStatusCode.Unauthorized)]
    [InlineData(true, HttpStatusCode.Forbidden)]
    public async Task ApproveRequiresAnAdmin(bool signedIn, HttpStatusCode expected)
    {
        if (signedIn)
            _client.DefaultRequestHeaders.Add("X-Test-Roles", "organizer");
        else
            _client.DefaultRequestHeaders.Authorization = null;

        using var response = await Approve(InReview);

        response.StatusCode.Should().Be(expected);
        (await StoredComment(InReview)).status.Should().Be(CommentStatus.InReview);
    }

    [Fact]
    public async Task RejectTakesInReviewAndPublishedCommentsAndSkipsPendingAndRejected()
    {
        using var response = await Reject(InReview, Published, Pending, Rejected, 99);

        await AssertResult(response, changed: [InReview, Published], skipped: [Pending, Rejected], notFound: [99]);
        var comment = await StoredComment(InReview);
        comment.status.Should().Be(CommentStatus.Rejected);
        comment.decision_source.Should().Be(CommentDecisionSource.Admin);
        comment.decision_actor_id.Should().Be(TestAuthHandler.DefaultSub);
        comment.decision_reason_code.Should().Be("harassment");
        (await StoredComment(Pending)).status.Should().Be(CommentStatus.Pending);
        var samples = await Samples();
        samples.Select(sample => sample.comment_id).Should().Equal(InReview, Published);
        samples.Should().AllSatisfy(sample =>
        {
            sample.decision.Should().Be(TrainingSampleDecision.Rejected);
            sample.label_source.Should().Be(LabelSource.Admin);
            sample.reason_code.Should().Be("harassment");
        });
    }

    [Theory]
    [InlineData("approve", TrainingSampleDecision.Published)]
    [InlineData("reject", TrainingSampleDecision.Rejected)]
    public async Task SampleKeepsWhatTheModelSaidNextToTheAdminsDecision(string action,
        TrainingSampleDecision decision)
    {
        var (id, _) = await CommentScoredIntoReview();

        using var response = await (action == "approve" ? Approve(id) : Reject(id));

        await AssertResult(response, changed: [id], skipped: [], notFound: []);
        var sample = (await Samples()).Should().ContainSingle().Subject;
        sample.decision.Should().Be(decision);
        sample.label_source.Should().Be(LabelSource.Admin);
        sample.model_label.Should().Be("offensive");
        sample.hate_probability.Should().Be(0.05);
        sample.offensive_probability.Should().Be(0.85);
        sample.neither_probability.Should().Be(0.10);
        sample.toxicity_score.Should().BeApproximately(0.90, 1e-9);
        sample.model_version.Should().Be("toxicity-v1");
    }

    [Fact]
    public async Task LaterDecisionOnAScoredCommentKeepsTheModelFieldsOnItsSample()
    {
        var (id, _) = await CommentScoredIntoReview();
        using var reject = await Reject(id);

        using var restore = await _client.PostAsync($"{AdminUrl}/{id}/restore", null);

        await AssertResult(restore, changed: [id], skipped: [], notFound: []);
        var sample = (await Samples()).Should().ContainSingle().Subject;
        sample.decision.Should().Be(TrainingSampleDecision.Published);
        sample.model_label.Should().Be("offensive");
        sample.toxicity_score.Should().BeApproximately(0.90, 1e-9);
    }

    [Theory]
    [InlineData("approve", CommentStatus.Published)]
    [InlineData("reject", CommentStatus.Rejected)]
    public async Task LateModelResultNeverOverridesAnAdminDecision(string action, CommentStatus expected)
    {
        var (id, request) = await CommentScoredIntoReview();
        using var response = await (action == "approve" ? Approve(id) : Reject(id));

        await _factory.DeliverResultAsync(ModerationPipeline.Scored(request, 0.9, 0.09, 0.01, "hate"));

        var comment = await StoredComment(id);
        comment.status.Should().Be(expected);
        comment.decision_source.Should().Be(CommentDecisionSource.Admin);
        comment.model_label.Should().Be("offensive");
        (await Samples()).Should().ContainSingle().Which.model_label.Should().Be("offensive");
        var late = await Query(db => db.ModerationResults.AsNoTracking().OrderBy(row => row.id).LastAsync());
        late.applied.Should().BeFalse();
        late.ignore_reason.Should().Be(ResultIgnoreReason.NotPending);
    }

    [Fact]
    public async Task RatingEditKeepsTheScoresForTheSample()
    {
        var (id, _) = await CommentScoredIntoReview();
        using var approve = await Approve(id);
        await EditAsAuthor(id, "Rude words");

        using var reject = await Reject(id);

        await AssertResult(reject, changed: [id], skipped: [], notFound: []);
        var sample = (await Samples()).Should().ContainSingle().Subject;
        sample.model_label.Should().Be("offensive");
        sample.model_version.Should().Be("toxicity-v1");
        sample.toxicity_score.Should().BeApproximately(0.90, 1e-9);
        sample.hate_probability.Should().Be(0.05);
        sample.offensive_probability.Should().Be(0.85);
        sample.neither_probability.Should().Be(0.10);
    }

    [Fact]
    public async Task TextEditLeavesTheSampleAloneUntilTheNewTextIsDecided()
    {
        var (id, _) = await CommentScoredIntoReview();
        using var approve = await Approve(id);

        await EditAsAuthor(id, "Completely different words");

        var untouched = (await Samples()).Should().ContainSingle().Subject;
        untouched.text.Should().Be("Rude words");
        untouched.decision.Should().Be(TrainingSampleDecision.Published);
        untouched.toxicity_score.Should().BeApproximately(0.90, 1e-9);
        using var early = await Reject(id);
        await AssertResult(early, changed: [], skipped: [id], notFound: []);

        var request = await _factory.RequestForAsync(id);
        await _factory.DeliverResultAsync(ModerationPipeline.Scored(request, 0.60, 0.35, 0.05, "hate"));
        using var reject = await Reject(id);

        await AssertResult(reject, changed: [id], skipped: [], notFound: []);
        var sample = (await Samples()).Should().ContainSingle().Subject;
        sample.text.Should().Be("Completely different words");
        sample.decision.Should().Be(TrainingSampleDecision.Rejected);
        sample.model_label.Should().Be("hate");
        sample.toxicity_score.Should().BeApproximately(0.95, 1e-9);
        sample.hate_probability.Should().Be(0.60);
    }

    private async Task EditAsAuthor(int id, string text)
    {
        using var edit = new HttpRequestMessage(HttpMethod.Put, $"{CommentsUrl}/{id}");
        edit.Headers.Add("X-Test-Sub", AuthorId);
        edit.Content = JsonContent.Create(new { comment = text, rating = 4 });
        using var edited = await _client.SendAsync(edit);
        edited.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    // seeded dates follow the ids
    [Theory]
    [InlineData("", new[] { 4, 3, 2, 1 })]
    [InlineData("?sort=", new[] { 4, 3, 2, 1 })]
    [InlineData("?sort=newest", new[] { 4, 3, 2, 1 })]
    [InlineData("?sort=oldest", new[] { 1, 2, 3, 4 })]
    [InlineData("?sort=oldest&pageSize=2&page=2", new[] { 3, 4 })]
    public async Task AdminListSortsByNewestUnlessOldestIsAsked(string query, int[] expected)
    {
        var page = await _client.GetFromJsonAsync<JsonElement>(AdminUrl + query);

        page.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetInt32())
            .Should().Equal(expected);
    }

    [Fact]
    public async Task OldestSortBreaksADateTieByTheLowerId()
    {
        await Query(db => db.UserComments.ExecuteUpdateAsync(setters =>
            setters.SetProperty(comment => comment.added_at, new DateTime(2026, 3, 1))));

        var page = await _client.GetFromJsonAsync<JsonElement>($"{AdminUrl}?sort=oldest");

        page.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetInt32())
            .Should().Equal(1, 2, 3, 4);
    }

    [Theory]
    [InlineData("random")]
    [InlineData("Oldest")]
    [InlineData("1")]
    public async Task UnknownSortIsRejected(string sort)
    {
        using var response = await _client.GetAsync($"{AdminUrl}?sort={sort}");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task AdminRowsCarryTheModelsVerdictOnlyForScoredComments()
    {
        var (id, _) = await CommentScoredIntoReview();

        var page = await _client.GetFromJsonAsync<JsonElement>($"{AdminUrl}?status=InReview");

        page.GetProperty("totalCount").GetInt32().Should().Be(2);
        var rows = page.GetProperty("items").EnumerateArray()
            .ToDictionary(item => item.GetProperty("id").GetInt32());
        rows[id].GetProperty("modelLabel").GetString().Should().Be("offensive");
        rows[id].GetProperty("toxicityScore").GetDouble().Should().BeApproximately(0.90, 1e-9);
        rows[id].GetProperty("hateProbability").GetDouble().Should().Be(0.05);
        rows[id].GetProperty("modelVersion").GetString().Should().Be("toxicity-v1");
        foreach (var field in new[] { "modelLabel", "toxicityScore", "hateProbability", "modelVersion" })
            rows[InReview].GetProperty(field).ValueKind.Should().Be(JsonValueKind.Null);
    }

    private async Task<(int Id, SentModerationRequest Request)> CommentScoredIntoReview()
    {
        using var create = new HttpRequestMessage(HttpMethod.Post, CommentsUrl);
        create.Headers.Add("X-Test-Sub", AuthorId);
        create.Content = JsonContent.Create(new { event_id = EventId, comment = "Rude words", rating = 1 });
        using var response = await _client.SendAsync(create);
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var id = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();

        var request = await _factory.RequestForAsync(id);
        await _factory.DeliverResultAsync(ModerationPipeline.Scored(request, 0.05, 0.85, 0.10, "offensive"));
        return (id, request);
    }

    private Task<HttpResponseMessage> Reject(params int[] ids) =>
        _client.PostAsJsonAsync($"{AdminUrl}/reject", new { ids, reasonCode = "harassment" });

    private Task<HttpResponseMessage> Approve(params int[] ids) =>
        _client.PostAsJsonAsync($"{AdminUrl}/approve", new { ids });

    private async Task<int[]> VisibleToOthers(string url)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue(TestAuthHandler.SchemeName);
        request.Headers.Add("X-Test-Sub", "2");
        request.Headers.Add("X-Test-Roles", "user");
        using var client = _factory.CreateDefaultClient();
        using var response = await client.SendAsync(request);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var comments = await response.Content.ReadFromJsonAsync<List<JsonElement>>();
        return comments!.Select(comment => comment.GetProperty("id").GetInt32()).ToArray();
    }

    private static async Task AssertResult(HttpResponseMessage response, int[] changed, int[] skipped, int[] notFound)
    {
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        Ids("changed").Should().Equal(changed);
        Ids("skipped").Should().Equal(skipped);
        Ids("notFound").Should().Equal(notFound);

        IEnumerable<int> Ids(string key) => result.GetProperty(key).EnumerateArray().Select(id => id.GetInt32());
    }

    private async Task<T> Query<T>(Func<UserProfileDbContext, Task<T>> query)
    {
        using var scope = _factory.Services.CreateScope();
        return await query(scope.ServiceProvider.GetRequiredService<UserProfileDbContext>());
    }

    private Task<UserComment> StoredComment(int id) =>
        Query(db => db.UserComments.AsNoTracking().SingleAsync(comment => comment.id == id));

    private Task<List<TrainingSample>> Samples() =>
        Query(db => db.TrainingSamples.AsNoTracking().OrderBy(sample => sample.comment_id).ToListAsync());

    private static UserComment Comment(int id, CommentStatus status, string text) => new()
    {
        id = id,
        user_id = AuthorId,
        event_id = EventId,
        comment = text,
        rating = 3,
        status = status,
        added_at = new DateTime(2026, 3, id)
    };
}
