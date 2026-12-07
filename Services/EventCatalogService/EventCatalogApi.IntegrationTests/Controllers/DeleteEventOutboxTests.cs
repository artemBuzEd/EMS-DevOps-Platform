using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Application.Messaging;
using Domain.Entities;
using Domain.ValueObjects;
using EventCatalogApi.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace EventCatalogApi.IntegrationTests.Controllers;

public class DeleteEventOutboxTests
{
    [Fact]
    public async Task DeleteWritesExactlyOneMessageAndThenCommits()
    {
        using var factory = new CustomWebApplicationFactory();
        var @event = await AddEvent(factory);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Correlation-Id", "correlation-28");
        var before = DateTime.UtcNow;

        using var response = await Delete(client, @event.Id);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(["begin", "event deleted", "message added", "commit"], factory.Journal);
        var message = Assert.Single(factory.Outbox.Messages);
        Assert.Equal("event.deleted", message.RoutingKey);
        Assert.Equal("correlation-28", message.CorrelationId);
        Assert.Null(message.SentAt);
        var body = JsonDocument.Parse(message.Payload).RootElement;
        Assert.Equal(["schema", "message_id", "event_id", "deleted_at", "correlation_id"],
            body.EnumerateObject().Select(property => property.Name));
        Assert.Equal(1, body.GetProperty("schema").GetInt32());
        Assert.Equal(message.Id, body.GetProperty("message_id").GetString());
        Assert.Equal(@event.Id, body.GetProperty("event_id").GetString());
        Assert.InRange(body.GetProperty("deleted_at").GetDateTime(), before, DateTime.UtcNow);
        Assert.Equal("correlation-28", body.GetProperty("correlation_id").GetString());
    }

    [Fact]
    public async Task AFailureBeforeTheCommitKeepsTheEventAndWritesNoMessage()
    {
        using var factory = new CustomWebApplicationFactory();
        var @event = await AddEvent(factory, "/uploads/events/poster.png");
        var picture = WritePicture(factory);
        factory.Outbox.FailWrites = true;
        using var client = factory.CreateClient();

        using var response = await Delete(client, @event.Id);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(["begin", "event deleted", "abort"], factory.Journal);
        Assert.Empty(factory.Outbox.Messages);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/events/{@event.Id}")).StatusCode);
        Assert.True(File.Exists(picture));
    }

    [Fact]
    public async Task ThePictureIsDeletedOnlyAfterTheCommit()
    {
        using var factory = new CustomWebApplicationFactory();
        var @event = await AddEvent(factory, "/uploads/events/poster.png");
        var picture = WritePicture(factory);
        using var client = factory.CreateClient();

        using var response = await Delete(client, @event.Id);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(["begin", "event deleted", "message added", "commit", "picture deleted"], factory.Journal);
        Assert.False(File.Exists(picture));
    }

    [Fact]
    public async Task APictureThatCannotBeDeletedDoesNotFailTheDelete()
    {
        using var factory = new CustomWebApplicationFactory();
        var @event = await AddEvent(factory, "/uploads/events/poster.png");
        factory.Files.FailDeletes = true;
        using var client = factory.CreateClient();

        using var response = await Delete(client, @event.Id);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Single(factory.Outbox.Messages);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/events/{@event.Id}")).StatusCode);
    }

    [Fact]
    public async Task TheMessageIsMarkedSentOnlyAfterTheBrokerConfirmsIt()
    {
        using var factory = new CustomWebApplicationFactory();
        var @event = await AddEvent(factory);
        using var client = factory.CreateClient();
        using var response = await Delete(client, @event.Id);
        factory.Journal.Clear();

        var succeeded = await SendPending(factory);

        Assert.True(succeeded);
        Assert.Equal(["confirmed", "marked sent"], factory.Journal);
        Assert.NotNull(Assert.Single(factory.Outbox.Messages).SentAt);
    }

    [Fact]
    public async Task AnUnconfirmedMessageStaysUnsentAndGoesOutLater()
    {
        using var factory = new CustomWebApplicationFactory();
        var @event = await AddEvent(factory);
        using var client = factory.CreateClient();
        using var response = await Delete(client, @event.Id);
        factory.Publisher.Unreachable = true;

        var succeeded = await SendPending(factory);

        Assert.False(succeeded);
        var message = Assert.Single(factory.Outbox.Messages);
        Assert.Null(message.SentAt);
        Assert.Equal(1, message.Attempts);
        Assert.Equal("The broker did not confirm the message.", message.LastError);

        factory.Publisher.Unreachable = false;
        Assert.True(await SendPending(factory));
        Assert.True(await SendPending(factory));

        Assert.Equal(message.Id, Assert.Single(factory.Publisher.Confirmed).Id);
        Assert.NotNull(message.SentAt);
    }

    private static async Task<bool> SendPending(CustomWebApplicationFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<OutboxDispatcher>()
            .SendPendingAsync(CancellationToken.None);
    }

    private static string WritePicture(CustomWebApplicationFactory factory)
    {
        var path = Path.Combine(factory.TestUploadPath, "events", "poster.png");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, [1, 2, 3]);
        return path;
    }

    private static Task<HttpResponseMessage> Delete(HttpClient client, string eventId) =>
        client.SendAsync(new HttpRequestMessage(HttpMethod.Delete, $"/api/events/{eventId}")
        {
            Content = JsonContent.Create(new { reason = "Duplicate event" })
        });

    private static async Task<Event> AddEvent(CustomWebApplicationFactory factory, string? pictureUrl = null)
    {
        var start = DateTime.UtcNow.AddDays(1);
        var @event = new Event("Concert", "A concert", new EventDateRange(start, start.AddHours(2)),
            new Location("1 Main Street", "Kyiv", "Ukraine"), new EventCategory("Music", "Music events"),
            "another-organizer", "1", 100);
        if (pictureUrl is not null)
            @event.SetPictureUrl(pictureUrl);
        await factory.Repository.AddAsync(@event);
        return @event;
    }
}
