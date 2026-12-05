using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Application.Events.Commands.DeleteEvent;
using Domain.Entities;
using Domain.ValueObjects;
using EventCatalogApi.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace EventCatalogApi.IntegrationTests.Controllers;

public class DeleteEventTests
{
    [Fact]
    public async Task AdminMustGiveAReason()
    {
        using var factory = new CustomWebApplicationFactory();
        var @event = await AddEvent(factory);
        using var client = factory.CreateClient();

        using var response = await client.DeleteAsync($"/api/events/{@event.Id}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/events/{@event.Id}")).StatusCode);
    }

    [Fact]
    public async Task AdminStillNeedsAReasonForTheirOwnEvent()
    {
        using var factory = new CustomWebApplicationFactory();
        var @event = await AddEvent(factory, TestAuthHandler.TestUserSub);
        using var client = factory.CreateClient();

        using var response = await client.DeleteAsync($"/api/events/{@event.Id}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task AnonymousCallerCannotDelete()
    {
        using var factory = new CustomWebApplicationFactory();
        var @event = await AddEvent(factory);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = null;

        using var response = await client.DeleteAsync($"/api/events/{@event.Id}");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task OrganizerCannotDeleteAnotherOrganizersEvent()
    {
        using var factory = new CustomWebApplicationFactory();
        var @event = await AddEvent(factory);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-Roles", "organizer");

        using var response = await client.DeleteAsync($"/api/events/{@event.Id}");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/events/{@event.Id}")).StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task AdminCannotDeleteWithABlankReason(string reason)
    {
        using var factory = new CustomWebApplicationFactory();
        var @event = await AddEvent(factory);
        using var client = factory.CreateClient();

        using var response = await DeleteWithJson(client, @event.Id, reason);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("reason", body.GetProperty("message").GetString(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/events/{@event.Id}")).StatusCode);
    }

    [Fact]
    public async Task AdminCannotDeleteWithAReasonOver500Characters()
    {
        using var factory = new CustomWebApplicationFactory();
        var @event = await AddEvent(factory);
        using var client = factory.CreateClient();

        using var response = await DeleteWithJson(client, @event.Id, new string('x', 501));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/events/{@event.Id}")).StatusCode);
    }

    [Fact]
    public async Task AdminCanDeleteWithAReasonAndTheEventIsGone()
    {
        using var factory = new CustomWebApplicationFactory();
        var @event = await AddEvent(factory);
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/events/{@event.Id}")).StatusCode);

        using var response = await DeleteWithJson(client, @event.Id, "  Duplicate event  ");
        using var lookup = await client.GetAsync($"/api/events/{@event.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, lookup.StatusCode);
    }

    [Fact]
    public async Task DeleteInvalidatesCachedLookupsWithDifferentIdCasing()
    {
        using var factory = new CustomWebApplicationFactory();
        var @event = await AddEvent(factory, id: "abcdef000000000000000001");
        using var client = factory.CreateClient();
        var uppercasePath = $"/api/events/{@event.Id.ToUpperInvariant()}";
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(uppercasePath)).StatusCode);

        using var response = await DeleteWithJson(client, @event.Id, "Duplicate event");
        using var lookup = await client.GetAsync(uppercasePath);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, lookup.StatusCode);
    }

    [Fact]
    public async Task OrganizerCanDeleteTheirOwnEventWithoutAReason()
    {
        using var factory = new CustomWebApplicationFactory();
        var @event = await AddEvent(factory, TestAuthHandler.TestUserSub);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-Roles", "organizer");

        using var response = await client.DeleteAsync($"/api/events/{@event.Id}");
        using var lookup = await client.GetAsync($"/api/events/{@event.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, lookup.StatusCode);
    }

    [Fact]
    public async Task OrganizerBodyIsIgnored()
    {
        using var factory = new CustomWebApplicationFactory();
        var @event = await AddEvent(factory, TestAuthHandler.TestUserSub);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-Roles", "organizer");
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"/api/events/{@event.Id}")
        {
            Content = new StringContent("not json", Encoding.UTF8, "application/json")
        };

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task AdminDeletionLogsTheTrimmedReasonAndBothPeople()
    {
        using var factory = new CustomWebApplicationFactory();
        var @event = await AddEvent(factory);
        var logs = new CapturingDeleteLogger();
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<ILogger<DeleteEventCommandHandler>>(logs)));
        using var client = host.CreateClient();
        var reason = new string('x', 500);

        using var response = await DeleteWithJson(client, @event.Id, $"  {reason}  ");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var entry = Assert.Single(logs.Entries);
        Assert.Equal("DeleteEvent", entry["Action"]);
        Assert.Equal(TestAuthHandler.TestUserSub, entry["AdminSubject"]);
        Assert.Equal(@event.Id, entry["EventId"]);
        Assert.Equal("another-organizer", entry["OrganizerId"]);
        Assert.Equal(reason, entry["Reason"]);
    }

    private sealed class CapturingDeleteLogger : ILogger<DeleteEventCommandHandler>
    {
        public List<IReadOnlyDictionary<string, object?>> Entries { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (state is IEnumerable<KeyValuePair<string, object?>> properties)
                Entries.Add(properties.ToDictionary(pair => pair.Key, pair => pair.Value));
        }
    }

    private static Task<HttpResponseMessage> DeleteWithJson(HttpClient client, string eventId, string reason) =>
        client.SendAsync(new HttpRequestMessage(HttpMethod.Delete, $"/api/events/{eventId}")
        {
            Content = JsonContent.Create(new { reason })
        });

    private static async Task<Event> AddEvent(CustomWebApplicationFactory factory,
        string organizer = "another-organizer", string? id = null)
    {
        var start = DateTime.UtcNow.AddDays(1);
        var @event = new Event("Concert", "A concert", new EventDateRange(start, start.AddHours(2)),
            new Location("1 Main Street", "Kyiv", "Ukraine"), new EventCategory("Music", "Music events"),
            organizer, "1", 100);
        if (id is not null)
            typeof(Domain.BaseEntity).GetProperty(nameof(Event.Id))!.SetValue(@event, id);
        await factory.Repository.AddAsync(@event);
        return @event;
    }
}
