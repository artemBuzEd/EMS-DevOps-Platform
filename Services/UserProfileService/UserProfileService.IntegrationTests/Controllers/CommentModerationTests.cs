using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using DAL.Entities;
using DAL.EntityConfig;
using FluentAssertions;
using Google.Protobuf;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using UserProfileApi.Protos;
using UserProfileService.IntegrationTests.Infrastructure;
using static UserProfileService.IntegrationTests.Infrastructure.ModerationPipeline;

namespace UserProfileService.IntegrationTests.Controllers;

public class CommentModerationTests : IDisposable
{
    private const string CommentsUrl = "/api/users/UserComment";
    private const string AdminUrl = "/api/users/admin/comments";
    private const string AuthorId = "1";
    private const string EventId = "6500000000000000000000ab";

    private readonly CustomWebApplicationFactory _factory = new();
    private readonly HttpClient _client;

    public CommentModerationTests()
    {
        _factory.InitializeDb();
        using var scope = _factory.Services.CreateScope();
        DatabaseSeeder.Seed(scope.ServiceProvider.GetRequiredService<UserProfileDbContext>());
        _client = _factory.CreateClient();
        _client.DefaultRequestHeaders.Authorization = null;
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [Fact]
    public async Task NewCommentIsPendingAndShownToItsAuthorAsAwaitingReview()
    {
        var created = await CreateComment("A lovely evening");

        created.GetProperty("status").GetString().Should().Be("AwaitingReview");
        created.GetProperty("awaiting_since").GetDateTimeOffset()
            .Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
        (await AdminStatus(Id(created))).Should().Be("Pending");
    }

    [Fact]
    public async Task NewCommentQueuesOneRequestForItsFirstVersion()
    {
        var created = await CreateComment("A lovely evening", correlationId: "trace-me");

        await _factory.SendPendingRequestsAsync();
        await _factory.SendPendingRequestsAsync();

        var request = _factory.Moderation.Sent.Should().ContainSingle().Subject;
        var body = request.Body;
        body.GetProperty("schema").GetInt32().Should().Be(1);
        body.GetProperty("message_id").GetGuid().Should().Be(request.MessageId);
        body.GetProperty("moderation_attempt_id").GetGuid().Should().NotBeEmpty();
        body.GetProperty("comment_id").GetInt32().Should().Be(Id(created));
        body.GetProperty("comment_version").GetInt32().Should().Be(1);
        body.GetProperty("text").GetString().Should().Be("A lovely evening");
        body.GetProperty("requested_at").GetString().Should().MatchRegex(@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{6}Z$");
        body.GetProperty("correlation_id").GetString().Should().Be("trace-me");
        request.CorrelationId.Should().Be("trace-me");
    }

    [Theory]
    [InlineData(null)]
    [InlineData(256)]
    public async Task MissingOrOversizedCorrelationIdIsReplacedWithANewOne(int? length)
    {
        var header = length is null ? null : new string('c', length.Value);

        await CreateComment(correlationId: header);
        await _factory.SendPendingRequestsAsync();

        var request = _factory.Moderation.Sent.Single();
        Guid.TryParse(request.CorrelationId, out _).Should().BeTrue();
        request.Body.GetProperty("correlation_id").GetString().Should().Be(request.CorrelationId);
    }

    [Fact]
    public async Task OutboxRowIsMarkedSentOnlyAfterTheBrokerConfirms()
    {
        await CreateComment();
        var sentWhileUnconfirmed = new List<DateTime?>();
        _factory.Moderation.BeforeConfirm = async () =>
            sentWhileUnconfirmed.Add((await Outbox()).Single().sent_at);

        await _factory.SendPendingRequestsAsync();

        sentWhileUnconfirmed.Should().Equal((DateTime?)null);
        var row = (await Outbox()).Single();
        row.sent_at.Should().NotBeNull();
        row.attempt_count.Should().Be(1);
    }

    [Fact]
    public async Task FailedPublishKeepsTheRowForTheNextTry()
    {
        await CreateComment();
        _factory.Moderation.Failure = new InvalidOperationException("broker unavailable");

        (await _factory.SendPendingRequestsAsync()).Should().BeFalse();

        var failed = (await Outbox()).Single();
        failed.sent_at.Should().BeNull();
        failed.attempt_count.Should().Be(1);
        failed.last_error.Should().Be("broker unavailable");

        _factory.Moderation.Failure = null;
        (await _factory.SendPendingRequestsAsync()).Should().BeTrue();

        _factory.Moderation.Sent.Should().ContainSingle();
        var sent = (await Outbox()).Single();
        sent.sent_at.Should().NotBeNull();
        sent.attempt_count.Should().Be(2);
        sent.last_error.Should().BeNull();
    }

    // default thresholds from ADR 0003 with auto reject off
    [Theory]
    [InlineData(0.05, 0.1500001, 0.7999999, "offensive", "Published")]
    [InlineData(0.05, 0.75, 0.20, "offensive", "InReview")]
    [InlineData(0.05, 0.85, 0.10, "offensive", "InReview")]
    [InlineData(0.0, 1.0, 0.0, "offensive", "InReview")]
    [InlineData(0.30, 0.0, 0.70, "neither", "InReview")]
    [InlineData(0.2999999, 0.0, 0.7000001, "neither", "Published")]
    public async Task ScoreDecidesTheStatus(double hate, double offensive, double neither, string label,
        string expected)
    {
        var id = Id(await CreateComment());
        var request = await _factory.RequestForAsync(id);

        var disposition = await _factory.DeliverResultAsync(Scored(request, hate, offensive, neither, label));

        disposition.Should().Be(BLL.Moderation.ResultDisposition.Ack);
        (await AdminStatus(id)).Should().Be(expected);
        var comment = await StoredComment(id);
        comment.decision_source.Should().Be(CommentDecisionSource.AiPolicy);
        comment.decision_reason_code.Should().BeNull();
        comment.decision_at.Should().NotBeNull();
        comment.judged_at.Should().NotBeNull();
        comment.toxicity_score.Should().BeApproximately(1 - neither, 1e-9);
        comment.hate_probability.Should().Be(hate);
        comment.offensive_probability.Should().Be(offensive);
        comment.neither_probability.Should().Be(neither);
        comment.model_label.Should().Be(label);
        comment.model_version.Should().Be("toxicity-v1");
        comment.policy_version.Should().Be(0);
    }

    [Theory]
    [InlineData(0.05, 0.8499999, 0.1000001, "offensive", "InReview", null)]
    [InlineData(0.05, 0.85, 0.10, "offensive", "Rejected", "toxic")]
    [InlineData(0.80, 0.15, 0.05, "hate", "Rejected", "hate")]
    [InlineData(0.30, 0.0, 0.70, "neither", "InReview", null)]
    [InlineData(0.0, 0.0, 1.0, "neither", "Published", null)]
    public async Task AutoRejectRejectsFromTheRejectThreshold(double hate, double offensive, double neither,
        string label, string expected, string? reason)
    {
        using var factory = _factory.WithWebHostBuilder(builder =>
            builder.UseSetting("Moderation:AutoRejectEnabled", "true"));
        using var client = factory.CreateClient();
        var id = Id(await CreateComment(client: client));
        await Send(factory);
        var request = _factory.Moderation.Sent.Single();

        await Deliver(factory, Scored(request, hate, offensive, neither, label));

        var comment = await StoredComment(id);
        comment.status.ToString().Should().Be(expected);
        comment.decision_source.Should().Be(CommentDecisionSource.AiPolicy);
        comment.decision_reason_code.Should().Be(reason);
    }

    [Fact]
    public async Task ThresholdsComeFromConfiguration()
    {
        using var factory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Moderation:ReviewThreshold", "0.50");
            builder.UseSetting("Moderation:HateReviewThreshold", "0.99");
        });
        using var client = factory.CreateClient();
        var id = Id(await CreateComment(client: client));
        await Send(factory);

        await Deliver(factory, Scored(_factory.Moderation.Sent.Single(), 0.4, 0.1, 0.5, "offensive"));

        (await StoredComment(id)).status.Should().Be(CommentStatus.InReview);
    }

    [Fact]
    public async Task AppliedResultIsRecorded()
    {
        var id = Id(await CreateComment());
        var request = await _factory.RequestForAsync(id);
        var messageId = Guid.NewGuid();

        await _factory.DeliverResultAsync(Scored(request, 0.01, 0.02, 0.97, messageId: messageId));

        var result = (await Results()).Should().ContainSingle().Subject;
        result.message_id.Should().Be(messageId);
        result.moderation_attempt_id.Should().Be(request.Body.GetProperty("moderation_attempt_id").GetGuid());
        result.comment_id.Should().Be(id);
        result.comment_version.Should().Be(1);
        result.outcome.Should().Be(ModerationOutcome.Scored);
        result.toxicity_score.Should().BeApproximately(0.03, 1e-9);
        result.hate_probability.Should().Be(0.01);
        result.offensive_probability.Should().Be(0.02);
        result.neither_probability.Should().Be(0.97);
        result.label.Should().Be("neither");
        result.model_version.Should().Be("toxicity-v1");
        result.scored_at.Should().BeCloseTo(new DateTime(2026, 12, 5, 21, 30, 1), TimeSpan.FromSeconds(1));
        result.processing_ms.Should().Be(42);
        result.error.Should().BeNull();
        result.received_at.Should().NotBe(default);
        result.applied.Should().BeTrue();
        result.ignore_reason.Should().BeNull();
    }

    [Fact]
    public async Task FailedOutcomeLeavesTheCommentPending()
    {
        var id = Id(await CreateComment());
        var request = await _factory.RequestForAsync(id);

        var disposition = await _factory.DeliverResultAsync(Failed(request));

        disposition.Should().Be(BLL.Moderation.ResultDisposition.Ack);
        (await AdminStatus(id)).Should().Be("Pending");
        var result = (await Results()).Single();
        result.applied.Should().BeFalse();
        result.ignore_reason.Should().Be(ResultIgnoreReason.Failed);
        result.error.Should().Be("RuntimeError: out of memory");
        result.toxicity_score.Should().BeNull();
    }

    [Fact]
    public async Task DuplicateMessageIsStoredOnceAndChangesNothing()
    {
        var id = Id(await CreateComment());
        var request = await _factory.RequestForAsync(id);
        var messageId = Guid.NewGuid();
        await _factory.DeliverResultAsync(Scored(request, 0.0, 0.0, 1.0, messageId: messageId));

        var disposition = await _factory.DeliverResultAsync(
            Scored(request, 0.0, 1.0, 0.0, "offensive", messageId: messageId));

        disposition.Should().Be(BLL.Moderation.ResultDisposition.Ack);
        (await AdminStatus(id)).Should().Be("Published");
        (await Results()).Should().ContainSingle().Which.applied.Should().BeTrue();
    }

    [Theory]
    [InlineData(true, 1, ResultIgnoreReason.StaleAttempt)]
    [InlineData(false, 2, ResultIgnoreReason.OldVersion)]
    public async Task ResultForAnotherAttemptOrVersionIsIgnored(bool otherAttempt, int version,
        ResultIgnoreReason reason)
    {
        var id = Id(await CreateComment());
        var request = await _factory.RequestForAsync(id);

        await _factory.DeliverResultAsync(Scored(request, 0.0, 0.0, 1.0,
            attemptId: otherAttempt ? Guid.NewGuid() : null, version: version));

        (await AdminStatus(id)).Should().Be("Pending");
        var result = (await Results()).Single();
        result.applied.Should().BeFalse();
        result.ignore_reason.Should().Be(reason);
    }

    [Fact]
    public async Task ResultAfterAnAdminDecisionIsIgnored()
    {
        var id = Id(await CreateComment());
        var request = await _factory.RequestForAsync(id);
        await _factory.DeliverResultAsync(Scored(request, 0.0, 0.0, 1.0));
        await AdminReject(id);

        await _factory.DeliverResultAsync(Scored(request, 0.0, 0.0, 1.0));

        var comment = await StoredComment(id);
        comment.status.Should().Be(CommentStatus.Rejected);
        comment.decision_source.Should().Be(CommentDecisionSource.Admin);
        (await Results()).Last().ignore_reason.Should().Be(ResultIgnoreReason.NotPending);
    }

    [Fact]
    public async Task ResultForADeletedCommentIsRecordedAsMissing()
    {
        var id = Id(await CreateComment());
        var request = await _factory.RequestForAsync(id);
        await _factory.DeliverResultAsync(Scored(request, 0.0, 0.0, 1.0));
        using var delete = Request(HttpMethod.Delete, $"{CommentsUrl}/{id}", AuthorId);
        (await _client.SendAsync(delete)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var disposition = await _factory.DeliverResultAsync(Scored(request, 0.0, 0.0, 1.0));

        disposition.Should().Be(BLL.Moderation.ResultDisposition.Ack);
        (await Results()).Last().ignore_reason.Should().Be(ResultIgnoreReason.CommentMissing);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"schema":2,"message_id":"0f8fad5b-d9cb-469f-a165-70867728950e","moderation_attempt_id":"7c9e6679-7425-40de-944b-e07fc1f90ae7","comment_id":1,"comment_version":1,"outcome":"failed","model_version":"v","scored_at":"2026-12-05T21:30:01Z","processing_ms":1}""")]
    [InlineData("""{"schema":1,"message_id":"0f8fad5b-d9cb-469f-a165-70867728950e","moderation_attempt_id":"7c9e6679-7425-40de-944b-e07fc1f90ae7","comment_id":1,"comment_version":1,"outcome":"scored","model_version":"v","scored_at":"2026-12-05T21:30:01Z","processing_ms":1}""")]
    [InlineData("""{"schema":1,"message_id":"0f8fad5b-d9cb-469f-a165-70867728950e","moderation_attempt_id":"7c9e6679-7425-40de-944b-e07fc1f90ae7","comment_id":1,"comment_version":1,"outcome":"scored","probabilities":{"hate":0,"offensive":0},"label":"neither","model_version":"v","scored_at":"2026-12-05T21:30:01Z","processing_ms":1}""")]
    [InlineData("""{"schema":1,"message_id":"0f8fad5b-d9cb-469f-a165-70867728950e","moderation_attempt_id":"7c9e6679-7425-40de-944b-e07fc1f90ae7","comment_id":1,"comment_version":1,"outcome":"maybe","model_version":"v","scored_at":"2026-12-05T21:30:01Z","processing_ms":1}""")]
    public async Task UnparseableResultIsRejectedAndNotStored(string body)
    {
        var disposition = await _factory.DeliverResultAsync(body);

        disposition.Should().Be(BLL.Moderation.ResultDisposition.Reject);
        (await Results()).Should().BeEmpty();
    }

    [Fact]
    public async Task DatabaseFailureAsksForRedeliveryAndChangesNothing()
    {
        var id = Id(await CreateComment());
        var request = await _factory.RequestForAsync(id);
        await Sql("CREATE TRIGGER no_results BEFORE INSERT ON ModerationResult BEGIN SELECT RAISE(ABORT, 'down'); END");

        var disposition = await _factory.DeliverResultAsync(Scored(request, 0.0, 0.0, 1.0));

        disposition.Should().Be(BLL.Moderation.ResultDisposition.Requeue);
        (await AdminStatus(id)).Should().Be("Pending");

        await Sql("DROP TRIGGER no_results");
        (await _factory.DeliverResultAsync(Scored(request, 0.0, 0.0, 1.0)))
            .Should().Be(BLL.Moderation.ResultDisposition.Ack);
        (await AdminStatus(id)).Should().Be("Published");
    }

    [Theory]
    [InlineData(0.0, 0.0)]
    [InlineData(0.0, 1.0)]
    public async Task AuthorSeesAnAwaitingCommentWithoutLearningWhichKind(double hate, double offensive)
    {
        var id = Id(await CreateComment());
        if (offensive > 0)
        {
            var request = await _factory.RequestForAsync(id);
            await _factory.DeliverResultAsync(Scored(request, hate, offensive, 0.0, "offensive"));
            (await AdminStatus(id)).Should().Be("InReview");
        }

        foreach (var url in new[] { $"{CommentsUrl}/ByUserId/{AuthorId}", $"{CommentsUrl}/mine?eventId={EventId}" })
        {
            var comment = (await Read(url, AuthorId)).Should().ContainSingle().Subject;
            Id(comment).Should().Be(id);
            comment.GetProperty("status").GetString().Should().Be("AwaitingReview");
            comment.GetProperty("awaiting_since").GetString().Should().EndWith("Z");
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("2")]
    public async Task OthersNeverSeeAnAwaitingCommentEvenAfterItsAuthorReadIt(string? viewer)
    {
        var id = Id(await CreateComment());
        (await Read($"{CommentsUrl}/ByUserId/{AuthorId}", AuthorId)).Should().ContainSingle();

        foreach (var url in new[]
                 {
                     $"{CommentsUrl}/ByUserId/{AuthorId}", $"{CommentsUrl}/ByEventId/{EventId}",
                     $"{CommentsUrl}/paginated?event_id={EventId}"
                 })
            (await Read(url, viewer)).Should().BeEmpty(url);

        // an admin reading as a plain visitor is no exception
        (await Read($"{CommentsUrl}/ByUserId/{AuthorId}", "2", "admin")).Should().BeEmpty();
        foreach (var url in new[] { $"{CommentsUrl}/{id}", $"{CommentsUrl}/userInfoByComment/{id}" })
        {
            using var request = Request(HttpMethod.Get, url, viewer);
            (await _client.SendAsync(request)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        }

        (await EventCommentsOverGrpc(EventId)).Should().BeEmpty();
    }

    [Fact]
    public async Task MineHoldsOnlyTheCallersVisibleCommentsForThatEvent()
    {
        var published = Id(await CreateComment("Published"));
        await _factory.PublishByModelAsync(published);
        var rejected = Id(await CreateComment("Rejected"));
        await _factory.PublishByModelAsync(rejected);
        await AdminReject(rejected);
        var waiting = Id(await CreateComment("Waiting"));
        await CreateComment("Another event", eventId: "6500000000000000000000cd");

        var mine = await Read($"{CommentsUrl}/mine?eventId={EventId}", AuthorId);

        mine.Select(c => (Id(c), c.GetProperty("status").GetString())).Should()
            .BeEquivalentTo(new[] { (published, "Published"), (waiting, "AwaitingReview") });
        (await Read($"{CommentsUrl}/mine?eventId={EventId}", "2")).Should().BeEmpty();
    }

    [Theory]
    [InlineData(null, "mine?eventId=6500000000000000000000ab", HttpStatusCode.Unauthorized)]
    [InlineData(AuthorId, "mine", HttpStatusCode.BadRequest)]
    public async Task MineNeedsACallerAndAnEvent(string? subject, string path, HttpStatusCode expected)
    {
        using var request = Request(HttpMethod.Get, $"{CommentsUrl}/{path}", subject);

        (await _client.SendAsync(request)).StatusCode.Should().Be(expected);
    }

    [Fact]
    public async Task PublishingClearsTheAuthorsCachedList()
    {
        var first = Id(await CreateComment());
        await _factory.PublishByModelAsync(first);
        (await Read($"{CommentsUrl}/ByUserId/{AuthorId}", null)).Should().ContainSingle();
        var second = Id(await CreateComment());

        await _factory.PublishByModelAsync(second);

        using var scope = _factory.Services.CreateScope();
        var cache = scope.ServiceProvider.GetRequiredService<IDistributedCache>();
        (await cache.GetStringAsync($"userComments_userId:{AuthorId}")).Should().BeNull();
        (await Read($"{CommentsUrl}/ByUserId/{AuthorId}", null)).Select(Id)
            .Should().BeEquivalentTo(new[] { first, second });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AuthorCannotDeleteAnAwaitingComment(bool inReview)
    {
        var id = Id(await CreateComment("Untouched"));
        if (inReview)
            await _factory.DeliverResultAsync(
                Scored(await _factory.RequestForAsync(id), 0.0, 1.0, 0.0, "offensive"));
        using var request = Request(HttpMethod.Delete, $"{CommentsUrl}/{id}", AuthorId);

        using var response = await _client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("detail").GetString().Should().Be("This comment is awaiting review");
        (await StoredComment(id)).comment.Should().Be("Untouched");
    }

    [Theory]
    [InlineData("PUT", "user", HttpStatusCode.NotFound)]
    [InlineData("DELETE", "user", HttpStatusCode.NotFound)]
    [InlineData("DELETE", "admin", HttpStatusCode.Forbidden)]
    public async Task OthersGetTheSameAnswerForAnAwaitingCommentAsForARejectedOne(string method, string role,
        HttpStatusCode expected)
    {
        var id = Id(await CreateComment());
        using var request = Request(new HttpMethod(method), $"{CommentsUrl}/{id}", "2", role);
        if (method == "PUT")
            request.Content = JsonContent.Create(new { comment = "Changed", rating = 5 });

        (await _client.SendAsync(request)).StatusCode.Should().Be(expected);
    }

    [Fact]
    public async Task EditingThePublishedTextSendsTheCommentBackToTheModel()
    {
        var id = Id(await CreateComment("A lovely evening"));
        await _factory.PublishByModelAsync(id);
        var first = await StoredComment(id);
        (await Read($"{CommentsUrl}/ByUserId/{AuthorId}", null)).Should().ContainSingle();

        (await Edit(id, "You are all idiots", correlationId: "edit-trace")).Should().Be(HttpStatusCode.NoContent);

        var comment = await StoredComment(id);
        comment.status.Should().Be(CommentStatus.Pending);
        comment.version.Should().Be(2);
        comment.is_changed.Should().BeTrue();
        comment.current_moderation_attempt_id.Should().NotBeNull()
            .And.NotBe(first.current_moderation_attempt_id!.Value);
        comment.toxicity_score.Should().BeNull();
        comment.hate_probability.Should().BeNull();
        comment.offensive_probability.Should().BeNull();
        comment.neither_probability.Should().BeNull();
        comment.model_label.Should().BeNull();
        comment.model_version.Should().BeNull();
        comment.policy_version.Should().BeNull();
        comment.judged_at.Should().BeNull();
        comment.decision_source.Should().BeNull();
        comment.decision_actor_id.Should().BeNull();
        comment.decision_at.Should().BeNull();
        comment.decision_reason_code.Should().BeNull();
        comment.decision_note.Should().BeNull();

        var row = (await Outbox()).Should().HaveCount(2).And.Subject.Last();
        row.comment_id.Should().Be(id);
        row.comment_version.Should().Be(2);
        row.moderation_attempt_id.Should().Be(comment.current_moderation_attempt_id!.Value);
        await _factory.SendPendingRequestsAsync();
        var request = _factory.Moderation.Sent.Last();
        request.Body.GetProperty("text").GetString().Should().Be("You are all idiots");
        request.Body.GetProperty("comment_version").GetInt32().Should().Be(2);
        request.CorrelationId.Should().Be("edit-trace");

        foreach (var url in new[] { $"{CommentsUrl}/ByUserId/{AuthorId}", $"{CommentsUrl}/ByEventId/{EventId}" })
        foreach (var viewer in new[] { null, "2" })
            (await Read(url, viewer)).Should().BeEmpty(url);
        var own = (await Read($"{CommentsUrl}/mine?eventId={EventId}", AuthorId)).Should().ContainSingle().Subject;
        own.GetProperty("status").GetString().Should().Be("AwaitingReview");
        own.GetProperty("comment").GetString().Should().Be("You are all idiots");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EditingAnAwaitingCommentSupersedesItsAttempt(bool inReview)
    {
        var id = Id(await CreateComment("First wording"));
        var first = await _factory.RequestForAsync(id);
        if (inReview)
        {
            await _factory.DeliverResultAsync(Scored(first, 0.0, 1.0, 0.0, "offensive"));
            (await AdminStatus(id)).Should().Be("InReview");
        }

        // pretend the first wording has been waiting a while
        await Query(db => db.ModerationOutbox.ExecuteUpdateAsync(setters =>
            setters.SetProperty(row => row.created_at, DateTime.UtcNow.AddHours(-1))));

        (await Edit(id, "Second wording")).Should().Be(HttpStatusCode.NoContent);

        var own = (await Read($"{CommentsUrl}/mine?eventId={EventId}", AuthorId)).Single();
        own.GetProperty("comment").GetString().Should().Be("Second wording");
        own.GetProperty("awaiting_since").GetDateTimeOffset()
            .Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));

        await _factory.DeliverResultAsync(Scored(first, 0.0, 0.0, 1.0));

        (await AdminStatus(id)).Should().Be("Pending");
        var late = (await Results()).Last();
        late.applied.Should().BeFalse();
        late.ignore_reason.Should().Be(ResultIgnoreReason.StaleAttempt);

        await _factory.SendPendingRequestsAsync();
        await _factory.DeliverResultAsync(Scored(_factory.Moderation.Sent.Last(), 0.0, 0.0, 1.0));

        (await AdminStatus(id)).Should().Be("Published");
        (await Results()).Last().applied.Should().BeTrue();
        (await Read($"{CommentsUrl}/ByEventId/{EventId}", null)).Should().ContainSingle()
            .Which.GetProperty("comment").GetString().Should().Be("Second wording");
    }

    [Theory]
    [InlineData("Published", 5)]
    [InlineData("Published", 3)]
    [InlineData("InReview", 5)]
    [InlineData("InReview", 3)]
    [InlineData("Pending", 5)]
    [InlineData("Pending", 3)]
    public async Task EditThatLeavesTheTextAloneKeepsTheModerationState(string status, int rating)
    {
        var id = Id(await CreateComment("Same words"));
        var request = await _factory.RequestForAsync(id);
        if (status == "Published")
            await _factory.DeliverResultAsync(Scored(request, 0.0, 0.0, 1.0));
        if (status == "InReview")
            await _factory.DeliverResultAsync(Scored(request, 0.0, 1.0, 0.0, "offensive"));
        var before = await StoredComment(id);

        (await Edit(id, "Same words", rating)).Should().Be(HttpStatusCode.NoContent);

        var after = await StoredComment(id);
        after.status.ToString().Should().Be(status);
        after.rating.Should().Be(rating);
        after.is_changed.Should().BeTrue();
        after.Should().BeEquivalentTo(before, options => options
            .Excluding(comment => comment.rating)
            .Excluding(comment => comment.is_changed)
            .Excluding(comment => comment.user));
        (await Outbox()).Should().ContainSingle();
    }

    [Fact]
    public async Task EditingARejectedCommentIsNotFound()
    {
        var id = Id(await CreateComment("Taken down"));
        await _factory.PublishByModelAsync(id);
        await AdminReject(id);

        (await Edit(id, "Another try")).Should().Be(HttpStatusCode.NotFound);

        var comment = await StoredComment(id);
        comment.comment.Should().Be("Taken down");
        comment.status.Should().Be(CommentStatus.Rejected);
        (await Outbox()).Should().ContainSingle();
    }

    [Fact]
    public async Task OnlyTheAuthorCanEditAPublishedComment()
    {
        var id = Id(await CreateComment("Mine"));
        await _factory.PublishByModelAsync(id);

        (await Edit(id, "Not mine", subject: "2")).Should().Be(HttpStatusCode.Forbidden);

        var comment = await StoredComment(id);
        comment.comment.Should().Be("Mine");
        comment.status.Should().Be(CommentStatus.Published);
        (await Outbox()).Should().ContainSingle();
    }

    [Fact]
    public async Task ResultLandingWhileTheTextIsEditedDoesNotLoseTheEdit()
    {
        var id = Id(await CreateComment("First wording"));
        var first = await _factory.RequestForAsync(id);
        _factory.Interleaved.BeforeNextTransaction(
            () => _factory.DeliverResultAsync(Scored(first, 0.0, 0.0, 1.0)));

        (await Edit(id, "Second wording")).Should().Be(HttpStatusCode.NoContent);

        (await Results()).Should().ContainSingle().Which.applied.Should().BeTrue();
        var comment = await StoredComment(id);
        comment.comment.Should().Be("Second wording");
        comment.status.Should().Be(CommentStatus.Pending);
        comment.version.Should().Be(2);
        comment.toxicity_score.Should().BeNull();
        comment.decision_source.Should().BeNull();
        (await Outbox()).Should().HaveCount(2).And.Subject.Last()
            .moderation_attempt_id.Should().Be(comment.current_moderation_attempt_id!.Value);
    }

    [Fact]
    public async Task ResultLandingWhileOnlyTheRatingIsEditedKeepsTheVerdict()
    {
        var id = Id(await CreateComment("Same words"));
        var first = await _factory.RequestForAsync(id);
        _factory.Interleaved.BeforeNextTransaction(
            () => _factory.DeliverResultAsync(Scored(first, 0.0, 0.0, 1.0)));

        (await Edit(id, "Same words", rating: 5)).Should().Be(HttpStatusCode.NoContent);

        var comment = await StoredComment(id);
        comment.rating.Should().Be(5);
        comment.status.Should().Be(CommentStatus.Published);
        comment.version.Should().Be(1);
        comment.toxicity_score.Should().NotBeNull();
        (await Outbox()).Should().ContainSingle();
    }

    [Theory]
    [InlineData("approve", HttpStatusCode.NoContent, CommentStatus.Pending)]
    [InlineData("reject", HttpStatusCode.NotFound, CommentStatus.Rejected)]
    public async Task AdminDecisionLandingDuringAnEditIsRespected(string action, HttpStatusCode expected,
        CommentStatus status)
    {
        var id = Id(await CreateComment("First wording"));
        await _factory.DeliverResultAsync(
            Scored(await _factory.RequestForAsync(id), 0.0, 1.0, 0.0, "offensive"));
        _factory.Interleaved.BeforeNextTransaction(
            () => action == "approve" ? AdminApprove(id) : AdminReject(id));

        (await Edit(id, "Second wording")).Should().Be(expected);

        (await StoredComment(id)).status.Should().Be(status);
    }

    [Fact]
    public async Task EditThatKeepsConflictingAnswersAwaitingReview()
    {
        var id = Id(await CreateComment("First wording"));
        await _factory.PublishByModelAsync(id);

        async Task Flip()
        {
            await Query(db => db.UserComments.ExecuteUpdateAsync(setters => setters.SetProperty(
                comment => comment.status,
                comment => comment.status == CommentStatus.Published
                    ? CommentStatus.InReview
                    : CommentStatus.Published)));
            _factory.Interleaved.BeforeNextTransaction(Flip);
        }

        _factory.Interleaved.BeforeNextTransaction(Flip);
        using var request = Request(HttpMethod.Put, $"{CommentsUrl}/{id}", AuthorId);
        request.Content = JsonContent.Create(new { comment = "Second wording", rating = 3 });

        using var response = await _client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("detail").GetString().Should().Be("This comment is awaiting review");
        var comment = await StoredComment(id);
        comment.comment.Should().Be("First wording");
        comment.version.Should().Be(1);
        (await Outbox()).Should().ContainSingle();
    }

    private async Task<JsonElement> CreateComment(string text = "Original comment", string? correlationId = null,
        HttpClient? client = null, string eventId = EventId)
    {
        using var request = Request(HttpMethod.Post, CommentsUrl, AuthorId);
        request.Content = JsonContent.Create(new { event_id = eventId, comment = text, rating = 3 });
        if (correlationId is not null)
            request.Headers.Add("X-Correlation-Id", correlationId);

        using var response = await (client ?? _client).SendAsync(request);
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private async Task<HttpStatusCode> Edit(int id, string text, int rating = 3, string subject = AuthorId,
        string? correlationId = null)
    {
        using var request = Request(HttpMethod.Put, $"{CommentsUrl}/{id}", subject);
        request.Content = JsonContent.Create(new { comment = text, rating });
        if (correlationId is not null)
            request.Headers.Add("X-Correlation-Id", correlationId);

        using var response = await _client.SendAsync(request);
        return response.StatusCode;
    }

    private static int Id(JsonElement comment) => comment.GetProperty("id").GetInt32();

    private static HttpRequestMessage Request(HttpMethod method, string url, string? subject, string role = "user")
    {
        var request = new HttpRequestMessage(method, url);
        if (subject is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue(TestAuthHandler.SchemeName);
            request.Headers.Add("X-Test-Sub", subject);
            request.Headers.Add("X-Test-Roles", role);
        }

        return request;
    }

    private async Task<List<JsonElement>> Read(string url, string? subject, string role = "user")
    {
        using var request = Request(HttpMethod.Get, url, subject, role);
        using var response = await _client.SendAsync(request);
        response.StatusCode.Should().Be(HttpStatusCode.OK, url);
        return (await response.Content.ReadFromJsonAsync<List<JsonElement>>())!;
    }

    private async Task<IReadOnlyList<EventCommentResponse>> EventCommentsOverGrpc(string eventId)
    {
        using var channel = GrpcChannel.ForAddress(_client.BaseAddress!,
            new GrpcChannelOptions { HttpClient = _client });
        var method = new Method<GetEventCommentsRequest, EventCommentsResponse>(
            MethodType.Unary, "users.UserProfile", "GetEventComments",
            Marshallers.Create(message => message.ToByteArray(), GetEventCommentsRequest.Parser.ParseFrom),
            Marshallers.Create(message => message.ToByteArray(), EventCommentsResponse.Parser.ParseFrom));
        var response = await channel.CreateCallInvoker().AsyncUnaryCall(
            method, null, new CallOptions(), new GetEventCommentsRequest { EventId = eventId });
        return response.Comments;
    }

    private async Task<string> AdminStatus(int id)
    {
        using var request = Request(HttpMethod.Get, $"{AdminUrl}?pageSize=100", TestAuthHandler.DefaultSub, "admin");
        using var response = await _client.SendAsync(request);
        var page = await response.Content.ReadFromJsonAsync<JsonElement>();
        return page.GetProperty("items").EnumerateArray().Single(item => item.GetProperty("id").GetInt32() == id)
            .GetProperty("status").GetString()!;
    }

    private async Task AdminApprove(int id)
    {
        using var request = Request(HttpMethod.Post, $"{AdminUrl}/approve", TestAuthHandler.DefaultSub, "admin");
        request.Content = JsonContent.Create(new { items = new[] { new { id, version = 1 } } });
        using var response = await _client.SendAsync(request);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private async Task AdminReject(int id)
    {
        using var request = Request(HttpMethod.Post, $"{AdminUrl}/reject", TestAuthHandler.DefaultSub, "admin");
        request.Content = JsonContent.Create(new { items = new[] { new { id, version = 1 } }, reasonCode = "spam" });
        using var response = await _client.SendAsync(request);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private static async Task Send(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> factory)
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<BLL.Moderation.OutboxDispatcher>()
            .SendPendingAsync(CancellationToken.None);
    }

    private static async Task Deliver(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> factory,
        string body)
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<BLL.Moderation.ModerationResultHandler>()
            .HandleAsync(System.Text.Encoding.UTF8.GetBytes(body), CancellationToken.None);
    }

    private async Task<T> Query<T>(Func<UserProfileDbContext, Task<T>> query)
    {
        using var scope = _factory.Services.CreateScope();
        return await query(scope.ServiceProvider.GetRequiredService<UserProfileDbContext>());
    }

    private Task<List<ModerationOutboxMessage>> Outbox() =>
        Query(db => db.ModerationOutbox.AsNoTracking().OrderBy(row => row.id).ToListAsync());

    private Task<List<ModerationResult>> Results() =>
        Query(db => db.ModerationResults.AsNoTracking().OrderBy(row => row.id).ToListAsync());

    private Task<UserComment> StoredComment(int id) =>
        Query(db => db.UserComments.AsNoTracking().SingleAsync(comment => comment.id == id));

    private Task<int> Sql(string sql) => Query(db => db.Database.ExecuteSqlRawAsync(sql));
}
