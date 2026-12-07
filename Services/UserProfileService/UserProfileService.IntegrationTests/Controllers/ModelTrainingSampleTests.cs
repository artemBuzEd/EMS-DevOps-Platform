using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BLL.Moderation;
using DAL.Entities;
using DAL.EntityConfig;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using UserProfileService.IntegrationTests.Infrastructure;
using static UserProfileService.IntegrationTests.Infrastructure.ModerationPipeline;

namespace UserProfileService.IntegrationTests.Controllers;

public class ModelTrainingSampleTests : IDisposable
{
    private const string CommentsUrl = "/api/users/UserComment";
    private const string AdminUrl = "/api/users/admin/comments";
    private const string AuthorId = "1";
    private const string EventId = "6500000000000000000000ab";

    private readonly CustomWebApplicationFactory _factory = new();
    private readonly HttpClient _client;

    public ModelTrainingSampleTests()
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
    public async Task ScoreAtTheThresholdKeepsAModelSample()
    {
        var id = await CreateComment("You are all idiots");

        await Score(id, hate: 0.02, offensive: 0.93, neither: 0.05, "offensive");

        var sample = (await Samples()).Should().ContainSingle().Subject;
        sample.comment_id.Should().Be(id);
        sample.text.Should().Be("You are all idiots");
        sample.label_source.Should().Be(LabelSource.Model);
        sample.decision.Should().Be(TrainingSampleDecision.Rejected);
        sample.reason_code.Should().Be("toxic");
        sample.note.Should().BeNull();
        sample.model_label.Should().Be("offensive");
        sample.hate_probability.Should().Be(0.02);
        sample.offensive_probability.Should().Be(0.93);
        sample.neither_probability.Should().Be(0.05);
        sample.toxicity_score.Should().BeApproximately(0.95, 1e-9);
        sample.model_version.Should().Be("toxicity-v1");
        sample.created_at.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
        sample.updated_at.Should().Be(sample.created_at);
        (await StoredComment(id)).status.Should().Be(CommentStatus.InReview);
    }

    [Theory]
    [InlineData(0.02, 0.9299999, 0.0500001, "offensive")]
    [InlineData(0.80, 0.10, 0.10, "hate")]
    public async Task ScoreBelowTheThresholdKeepsNothing(double hate, double offensive, double neither, string label)
    {
        var id = await CreateComment("Borderline");

        await Score(id, hate, offensive, neither, label);

        (await StoredComment(id)).status.Should().Be(CommentStatus.InReview);
        (await Samples()).Should().BeEmpty();
    }

    // the threshold is lowered so that only the label can keep the sample out
    [Fact]
    public async Task NeitherIsNeverKept()
    {
        using var factory = WithThreshold("0.000001");
        using var client = factory.CreateClient();
        var id = await CreateComment("Це звичайний коментар", client);

        await Score(id, hate: 0.30, offensive: 0.30, neither: 0.40, "neither", factory);

        (await StoredComment(id)).status.Should().NotBe(CommentStatus.Pending);
        (await Samples()).Should().BeEmpty();
    }

    [Theory]
    [InlineData(false, 0.80, "hate", "hate", CommentStatus.InReview)]
    [InlineData(false, 0.10, "offensive", "toxic", CommentStatus.InReview)]
    [InlineData(true, 0.80, "hate", "hate", CommentStatus.Rejected)]
    [InlineData(true, 0.10, "offensive", "toxic", CommentStatus.Rejected)]
    public async Task SampleIsKeptWhateverStatusTheCommentGets(bool autoReject, double hate, string label,
        string reason, CommentStatus status)
    {
        using var factory = _factory.WithWebHostBuilder(builder =>
            builder.UseSetting("Moderation:AutoRejectEnabled", autoReject.ToString()));
        using var client = factory.CreateClient();
        var id = await CreateComment("Harmful words", client);

        await Score(id, hate, offensive: 0.99 - hate, neither: 0.01, label, factory);

        (await StoredComment(id)).status.Should().Be(status);
        var sample = (await Samples()).Should().ContainSingle().Subject;
        sample.label_source.Should().Be(LabelSource.Model);
        sample.decision.Should().Be(TrainingSampleDecision.Rejected);
        sample.model_label.Should().Be(label);
        sample.reason_code.Should().Be(reason);
    }

    [Fact]
    public async Task FailedResultKeepsNothing()
    {
        var id = await CreateComment("Not scored");
        var request = await _factory.RequestForAsync(id);

        await _factory.DeliverResultAsync(Failed(request));

        (await Samples()).Should().BeEmpty();
    }

    [Theory]
    [InlineData(true, 1, ResultIgnoreReason.StaleAttempt)]
    [InlineData(false, 2, ResultIgnoreReason.OldVersion)]
    public async Task ResultForAnotherAttemptOrVersionKeepsNothing(bool otherAttempt, int version,
        ResultIgnoreReason reason)
    {
        var id = await CreateComment("Harmful words");
        var request = await _factory.RequestForAsync(id);

        await _factory.DeliverResultAsync(Scored(request, 0.0, 1.0, 0.0, "offensive",
            attemptId: otherAttempt ? Guid.NewGuid() : null, version: version));

        (await LastIgnoreReason()).Should().Be(reason);
        (await Samples()).Should().BeEmpty();
    }

    [Fact]
    public async Task ResultForACommentThatIsNoLongerPendingKeepsNothing()
    {
        var id = await CreateComment("Harmful words");
        var request = await _factory.RequestForAsync(id);
        await _factory.DeliverResultAsync(Scored(request, 0.0, 0.9, 0.1, "offensive"));

        await _factory.DeliverResultAsync(Scored(request, 0.0, 1.0, 0.0, "offensive"));

        (await LastIgnoreReason()).Should().Be(ResultIgnoreReason.NotPending);
        (await Samples()).Should().BeEmpty();
    }

    // the first delivery is ignored so the comment is still pending when the message comes again
    [Fact]
    public async Task DuplicateMessageKeepsNothing()
    {
        var id = await CreateComment("Harmful words");
        var request = await _factory.RequestForAsync(id);
        var messageId = Guid.NewGuid();
        await _factory.DeliverResultAsync(Scored(request, 0.0, 1.0, 0.0, "offensive",
            messageId: messageId, attemptId: Guid.NewGuid()));

        await _factory.DeliverResultAsync(Scored(request, 0.0, 1.0, 0.0, "offensive", messageId: messageId));

        (await StoredComment(id)).status.Should().Be(CommentStatus.Pending);
        (await Samples()).Should().BeEmpty();
    }

    [Fact]
    public async Task ConfidentScoreLeavesAnAdminSampleAlone()
    {
        var id = await CreateComment("Fine by the admin");
        await Score(id, 0.0, 0.9, 0.1, "offensive");
        await Approve(id);
        var admin = (await Samples()).Should().ContainSingle().Subject;
        await Edit(id, "Now something vile");

        await Score(id, 0.9, 0.1, 0.0, "hate");

        (await StoredComment(id)).status.Should().Be(CommentStatus.InReview);
        (await Samples()).Should().ContainSingle().Which.Should().BeEquivalentTo(admin);
    }

    [Fact]
    public async Task AdminDecisionReplacesAModelSample()
    {
        var id = await CreateComment("Sounds worse than it is");
        await Score(id, 0.0, 1.0, 0.0, "offensive");
        var model = (await Samples()).Should().ContainSingle().Subject;

        await Approve(id);

        var sample = (await Samples()).Should().ContainSingle().Subject;
        sample.label_source.Should().Be(LabelSource.Admin);
        sample.decision.Should().Be(TrainingSampleDecision.Published);
        sample.reason_code.Should().BeNull();
        sample.model_label.Should().Be("offensive");
        sample.created_at.Should().Be(model.created_at);
    }

    [Fact]
    public async Task EditScoredAboveTheThresholdReplacesTheModelSample()
    {
        var id = await CreateComment("First insult");
        await Score(id, 0.0, 1.0, 0.0, "offensive");
        var first = (await Samples()).Should().ContainSingle().Subject;
        await Edit(id, "Second insult");

        await Score(id, 0.97, 0.01, 0.02, "hate");

        var sample = (await Samples()).Should().ContainSingle().Subject;
        sample.text.Should().Be("Second insult");
        sample.label_source.Should().Be(LabelSource.Model);
        sample.model_label.Should().Be("hate");
        sample.reason_code.Should().Be("hate");
        sample.hate_probability.Should().Be(0.97);
        sample.offensive_probability.Should().Be(0.01);
        sample.neither_probability.Should().Be(0.02);
        sample.toxicity_score.Should().BeApproximately(0.98, 1e-9);
        sample.created_at.Should().Be(first.created_at);
        sample.updated_at.Should().BeAfter(first.updated_at);
    }

    [Theory]
    [InlineData("0.60", 0.40, true)]
    [InlineData("0.60", 0.4000001, false)]
    [InlineData("1", 0.0, true)]
    [InlineData("1", 0.0000001, false)]
    public async Task ThresholdComesFromConfiguration(string threshold, double neither, bool kept)
    {
        using var factory = WithThreshold(threshold);
        using var client = factory.CreateClient();
        var id = await CreateComment("Harmful words", client);

        await Score(id, 0.0, 1 - neither, neither, "offensive", factory);

        (await Samples()).Should().HaveCount(kept ? 1 : 0);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-0.5")]
    [InlineData("1.000001")]
    [InlineData("high")]
    public void InvalidThresholdStopsTheServiceStarting(string threshold)
    {
        using var factory = WithThreshold(threshold);

        var start = () => factory.CreateClient();

        start.Should().Throw<Exception>().Which.ToString().Should().Contain("PseudoLabelThreshold");
    }

    [Theory]
    [InlineData("ModerationResult")]
    [InlineData("TrainingSample")]
    public async Task FailedTransactionKeepsNeitherTheSampleNorTheVerdict(string table)
    {
        var id = await CreateComment("Harmful words");
        var request = await _factory.RequestForAsync(id);
        await Sql($"CREATE TRIGGER write_fails BEFORE INSERT ON \"{table}\" BEGIN SELECT RAISE(ABORT, 'down'); END");

        var disposition = await _factory.DeliverResultAsync(Scored(request, 0.0, 1.0, 0.0, "offensive"));

        disposition.Should().Be(ResultDisposition.Requeue);
        (await Samples()).Should().BeEmpty();
        (await StoredComment(id)).status.Should().Be(CommentStatus.Pending);
    }

    private async Task<int> CreateComment(string text, HttpClient? client = null)
    {
        using var request = AsAuthor(HttpMethod.Post, CommentsUrl);
        request.Content = JsonContent.Create(new { event_id = EventId, comment = text, rating = 3 });

        using var response = await (client ?? _client).SendAsync(request);
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = await response.Content.ReadFromJsonAsync<JsonElement>();
        return created.GetProperty("id").GetInt32();
    }

    private static HttpRequestMessage AsAuthor(HttpMethod method, string url)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue(TestAuthHandler.SchemeName);
        request.Headers.Add("X-Test-Sub", AuthorId);
        request.Headers.Add("X-Test-Roles", "user");
        return request;
    }

    private async Task Edit(int id, string text)
    {
        using var request = AsAuthor(HttpMethod.Put, $"{CommentsUrl}/{id}");
        request.Content = JsonContent.Create(new { comment = text, rating = 3 });
        using var response = await _client.SendAsync(request);
        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    private async Task Approve(int id)
    {
        using var response = await _client.PostAsJsonAsync($"{AdminUrl}/approve",
            new { items = new[] { new { id, version = 1 } } });
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private WebApplicationFactory<Program> WithThreshold(string threshold) =>
        _factory.WithWebHostBuilder(builder =>
            builder.UseSetting("TrainingSamples:PseudoLabelThreshold", threshold));

    // a derived host shares the database and broker fake but reads its own settings
    private async Task Score(int id, double hate, double offensive, double neither, string label,
        WebApplicationFactory<Program>? host = null)
    {
        var request = await _factory.RequestForAsync(id);
        var disposition = await (host ?? _factory)
            .DeliverResultAsync(Scored(request, hate, offensive, neither, label));
        disposition.Should().Be(ResultDisposition.Ack);
    }

    private async Task<T> Query<T>(Func<UserProfileDbContext, Task<T>> query)
    {
        using var scope = _factory.Services.CreateScope();
        return await query(scope.ServiceProvider.GetRequiredService<UserProfileDbContext>());
    }

    private Task<List<TrainingSample>> Samples() =>
        Query(db => db.TrainingSamples.AsNoTracking().OrderBy(sample => sample.comment_id).ToListAsync());

    private Task<UserComment> StoredComment(int id) =>
        Query(db => db.UserComments.AsNoTracking().SingleAsync(comment => comment.id == id));

    private Task<ResultIgnoreReason?> LastIgnoreReason() =>
        Query(db => db.ModerationResults.OrderByDescending(row => row.id).Select(row => row.ignore_reason)
            .FirstAsync());

    private Task<int> Sql(string sql) => Query(db => db.Database.ExecuteSqlRawAsync(sql));
}
