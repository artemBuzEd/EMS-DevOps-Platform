using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using BLL.Events;
using BLL.Moderation;
using Common.Messaging;
using DAL.Entities;
using DAL.EntityConfig;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using UserProfileService.IntegrationTests.Infrastructure;
using static UserProfileService.IntegrationTests.Infrastructure.ModerationPipeline;

namespace UserProfileService.IntegrationTests.Controllers;

public class EventDeletedTests : IDisposable
{
    private const string CommentsUrl = "/api/users/UserComment";
    private const string DeletedEvent = "6500000000000000000000ab";
    private const string OtherEvent = "6500000000000000000000cd";

    private readonly CustomWebApplicationFactory _factory = new();
    private readonly HttpClient _client;

    public EventDeletedTests()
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
    public async Task CommentsOfEveryStatusAndCalendarEntriesOfTheEventAreDeleted()
    {
        await Seed(db =>
        {
            foreach (var status in Enum.GetValues<CommentStatus>())
                db.UserComments.Add(Comment("1", DeletedEvent, status));
            // stored ids keep the casing the client sent
            db.UserComments.Add(Comment("2", DeletedEvent.ToUpperInvariant(), CommentStatus.Published));
            db.UserComments.Add(Comment("1", OtherEvent, CommentStatus.Published));
            db.UserEventCalendars.Add(Entry("1", DeletedEvent));
            db.UserEventCalendars.Add(Entry("2", DeletedEvent.ToUpperInvariant()));
            db.UserEventCalendars.Add(Entry("1", OtherEvent));
        });

        var disposition = await Deliver(Message(DeletedEvent));

        disposition.Should().Be(ResultDisposition.Ack);
        (await Query(db => db.UserComments.Select(c => c.event_id))).Should().Equal(OtherEvent);
        (await Query(db => db.UserEventCalendars.Select(c => c.event_id))).Should().Equal(OtherEvent);
    }

    [Fact]
    public async Task TrainingSamplesAndModerationRecordsAreKept()
    {
        var id = await CreateComment("You are all idiots");
        var request = await _factory.RequestForAsync(id);
        await _factory.DeliverResultAsync(Scored(request, 0.0, 1.0, 0.0, "offensive"));
        var waiting = await CreateComment("Still waiting for a score");

        await Deliver(Message(DeletedEvent));

        (await Query(db => db.UserComments)).Should().BeEmpty();
        (await Query(db => db.TrainingSamples)).Should().ContainSingle().Which.comment_id.Should().Be(id);
        (await Query(db => db.ModerationResults)).Should().ContainSingle();
        (await Query(db => db.ModerationOutbox.Where(o => o.sent_at == null)))
            .Should().ContainSingle().Which.comment_id.Should().Be(waiting);

        var late = await _factory.RequestForAsync(waiting);
        var disposition = await _factory.DeliverResultAsync(Scored(late, 0.0, 1.0, 0.0, "offensive"));

        disposition.Should().Be(ResultDisposition.Ack);
        (await Query(db => db.ModerationResults.OrderBy(r => r.id))).Last().ignore_reason
            .Should().Be(ResultIgnoreReason.CommentMissing);
        (await Query(db => db.TrainingSamples)).Should().ContainSingle();
    }

    [Fact]
    public async Task ARepeatedMessageDeletesNothingMore()
    {
        await Seed(db =>
        {
            db.UserComments.Add(Comment("1", DeletedEvent, CommentStatus.Published));
            db.UserComments.Add(Comment("1", OtherEvent, CommentStatus.Published));
            db.UserEventCalendars.Add(Entry("1", OtherEvent));
        });
        var message = Message(DeletedEvent);
        await Deliver(message);

        var disposition = await Deliver(message);

        disposition.Should().Be(ResultDisposition.Ack);
        (await Query(db => db.UserComments)).Should().ContainSingle().Which.event_id.Should().Be(OtherEvent);
        (await Query(db => db.UserEventCalendars)).Should().ContainSingle();
    }

    [Theory]
    [InlineData("secret text that is not json")]
    [InlineData("null")]
    [InlineData("""{"schema":2,"message_id":"11111111-1111-1111-1111-111111111111","event_id":"6500000000000000000000ab","deleted_at":"2026-12-07T10:00:00Z","note":"secret"}""")]
    [InlineData("""{"schema":1,"message_id":"11111111-1111-1111-1111-111111111111","deleted_at":"2026-12-07T10:00:00Z","note":"secret"}""")]
    [InlineData("""{"schema":1,"message_id":"11111111-1111-1111-1111-111111111111","event_id":"secret","deleted_at":"2026-12-07T10:00:00Z"}""")]
    public async Task AnUnreadableMessageIsRejectedWithoutLoggingItsBody(string body)
    {
        var logs = new CapturingLogger<EventDeletedHandler>();
        using var factory = WithLogger(logs);
        await Seed(db => db.UserComments.Add(Comment("1", DeletedEvent, CommentStatus.Published)));

        var disposition = await Deliver(body, factory);

        disposition.Should().Be(ResultDisposition.Reject);
        (await Query(db => db.UserComments)).Should().ContainSingle();
        var entry = logs.Entries.Should().ContainSingle().Subject;
        entry.Level.Should().Be(LogLevel.Warning);
        entry.Message.Should().NotContain("secret");
        entry.Exception.Should().BeNull();
    }

    [Fact]
    public async Task ADatabaseFailureRequeuesAndDeletesNothing()
    {
        await Seed(db =>
        {
            db.UserComments.Add(Comment("1", DeletedEvent, CommentStatus.Published));
            db.UserEventCalendars.Add(Entry("1", DeletedEvent));
        });
        _factory.ProfileWrites.FailNext("DELETE FROM \"UserEventCalendar\"");

        var disposition = await Deliver(Message(DeletedEvent));

        disposition.Should().Be(ResultDisposition.Requeue);
        (await Query(db => db.UserComments)).Should().ContainSingle();
        (await Query(db => db.UserEventCalendars)).Should().ContainSingle();
        (await Deliver(Message(DeletedEvent))).Should().Be(ResultDisposition.Ack);
        (await Query(db => db.UserComments)).Should().BeEmpty();
    }

    [Fact]
    public async Task TheCachesOfTheAffectedAuthorsAreCleared()
    {
        await Seed(db =>
        {
            db.UserComments.Add(Comment("1", DeletedEvent, CommentStatus.Published));
            db.UserComments.Add(Comment("2", DeletedEvent, CommentStatus.Rejected));
            db.UserComments.Add(Comment("test-user-sub", OtherEvent, CommentStatus.Published));
        });
        var cache = _factory.Services.GetRequiredService<IDistributedCache>();
        foreach (var author in new[] { "1", "2", "test-user-sub" })
            await cache.SetStringAsync($"userComments_userId:{author}", "[]");

        await Deliver(Message(DeletedEvent));

        (await cache.GetStringAsync("userComments_userId:1")).Should().BeNull();
        (await cache.GetStringAsync("userComments_userId:2")).Should().BeNull();
        (await cache.GetStringAsync("userComments_userId:test-user-sub")).Should().NotBeNull();
    }

    [Fact]
    public async Task OneLogEntrySaysHowManyRowsWereDeleted()
    {
        var logs = new CapturingLogger<EventDeletedHandler>();
        using var factory = WithLogger(logs);
        await Seed(db =>
        {
            db.UserComments.Add(Comment("1", DeletedEvent, CommentStatus.Published));
            db.UserComments.Add(Comment("2", DeletedEvent, CommentStatus.Pending));
            db.UserEventCalendars.Add(Entry("1", DeletedEvent));
        });

        await Deliver(Message(DeletedEvent), factory);

        var entry = logs.Entries.Should().ContainSingle().Subject;
        entry.Properties["EventId"].Should().Be(DeletedEvent);
        entry.Properties["CommentCount"].Should().Be(2);
        entry.Properties["CalendarEntryCount"].Should().Be(1);
        entry.Properties["CorrelationId"].Should().Be("correlation-28");
    }

    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> WithLogger(
        CapturingLogger<EventDeletedHandler> logs) =>
        _factory.WithWebHostBuilder(builder => Microsoft.AspNetCore.TestHost.WebHostBuilderExtensions
            .ConfigureTestServices(builder, services => services.AddSingleton<ILogger<EventDeletedHandler>>(logs)));

    private static string Message(string eventId) =>
        EventDeleted.For(eventId, DateTime.UtcNow, "correlation-28").ToJson();

    private async Task<ResultDisposition> Deliver(string body,
        Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program>? factory = null)
    {
        using var scope = (factory ?? _factory).Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<EventDeletedHandler>()
            .HandleAsync(Encoding.UTF8.GetBytes(body), CancellationToken.None);
    }

    private async Task<int> CreateComment(string text)
    {
        var response = await _client.PostAsJsonAsync(CommentsUrl,
            new { event_id = DeletedEvent, comment = text, rating = 4 });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
    }

    private async Task Seed(Action<UserProfileDbContext> add)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<UserProfileDbContext>();
        add(db);
        await db.SaveChangesAsync();
    }

    private async Task<List<T>> Query<T>(Func<UserProfileDbContext, IQueryable<T>> query) where T : class
    {
        using var scope = _factory.Services.CreateScope();
        return await query(scope.ServiceProvider.GetRequiredService<UserProfileDbContext>()).ToListAsync();
    }

    private static UserComment Comment(string author, string eventId, CommentStatus status) =>
        new() { user_id = author, event_id = eventId, comment = "A comment", rating = 4, status = status };

    private static UserEventCalendar Entry(string userId, string eventId) =>
        new() { user_id = userId, event_id = eventId, status = "Registered" };
}
