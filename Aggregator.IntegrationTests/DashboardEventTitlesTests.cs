using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Aggregator.IntegrationTests.Infrastructure;
using EventCatalogApi.Protos;
using Grpc.Core;
using Moq;

namespace Aggregator.IntegrationTests;

public class DashboardEventTitlesTests
{
    [Fact]
    public async Task MalformedEventIdDoesNotHideOtherEventTitles()
    {
        const string eventId = "6500000000000000000000ab";
        using var factory = new CustomWebApplicationFactory
        {
            SendDownstreamAsync = (request, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = request.RequestUri!.AbsolutePath switch
                {
                    var path when path.Contains("UserEventCalendar") => JsonContent.Create(new[]
                    {
                        new { id = 1, user_id = "test-user", event_id = "bad-id", status = "Interested" },
                        new { id = 2, user_id = "test-user", event_id = eventId.ToUpperInvariant(), status = "Interested" }
                    }),
                    var path when path.Contains("UserComment") => JsonContent.Create(new[]
                    {
                        new { id = 3, user_id = "test-user", event_id = eventId, comment = "Great", rating = 5 }
                    }),
                    _ => JsonContent.Create(new { user_id = "test-user", first_name = "Test", last_name = "User" })
                }
            })
        };
        factory.EventCatalogClient.Setup(client => client.GetEventsByIdsAsync(
                It.IsAny<GetEventsByIdsRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                var response = new GetEventsByIdsResponse();
                response.Events.Add(new EventBasicInfoResponse { Id = eventId, Title = "Concert" });
                return new AsyncUnaryCall<GetEventsByIdsResponse>(Task.FromResult(response), Task.FromResult(new Metadata()),
                    () => Status.DefaultSuccess, () => new Metadata(), () => { });
            });
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "test-organizer");

        var dashboard = await client.GetFromJsonAsync<JsonElement>("/api/aggregated/user-dashboard");

        var calendars = dashboard.GetProperty("myCalendars").EnumerateArray().ToArray();
        Assert.Contains(calendars, calendar =>
            calendar.GetProperty("eventId").GetString() == eventId.ToUpperInvariant() &&
            calendar.GetProperty("eventTitle").GetString() == "Concert");
        Assert.Equal("Concert", dashboard.GetProperty("myComments")[0].GetProperty("eventTitle").GetString());
    }
    private const string LiveId = "650000000000000000000001";
    private const string DeletedId = "650000000000000000000002";
    private const string OtherLiveId = "650000000000000000000003";
    private const string OtherDeletedId = "650000000000000000000004";

    [Fact]
    public async Task DeletedEventIsSkippedFromCommentsAndCalendars()
    {
        using var factory = DashboardFactory(
            comments: new[] { Comment(1, LiveId), Comment(2, DeletedId) },
            calendars: new[] { Calendar(3, LiveId), Calendar(4, DeletedId) });
        SetupLookup(factory, (LiveId, "Concert"));

        var dashboard = await GetDashboardAsync(factory);

        Assert.Equal(new[] { 1 }, Ids(dashboard, "myComments", "commentId"));
        Assert.Equal(new[] { 3 }, Ids(dashboard, "myCalendars", "calendarId"));
    }

    [Theory]
    [InlineData(StatusCode.Unavailable)]
    [InlineData(StatusCode.DeadlineExceeded)]
    public async Task FailedLookupKeepsEveryEntryWithoutTitles(StatusCode failure)
    {
        using var factory = DashboardFactory(
            comments: new[] { Comment(1, LiveId), Comment(2, DeletedId) },
            calendars: new[] { Calendar(3, LiveId), Calendar(4, DeletedId) });
        SetupFailingLookup(factory, failure);

        var dashboard = await GetDashboardAsync(factory);

        Assert.Equal(new[] { 1, 2 }, Ids(dashboard, "myComments", "commentId"));
        Assert.Equal(new[] { 3, 4 }, Ids(dashboard, "myCalendars", "calendarId"));
        Assert.All(dashboard.GetProperty("myComments").EnumerateArray(),
            c => Assert.Equal(JsonValueKind.Null, c.GetProperty("eventTitle").ValueKind));
        Assert.All(dashboard.GetProperty("myCalendars").EnumerateArray(),
            c => Assert.Equal(JsonValueKind.Null, c.GetProperty("eventTitle").ValueKind));
    }

    [Fact]
    public async Task EntriesOfExistingEventsKeepTheirTitles()
    {
        using var factory = DashboardFactory(
            comments: new[] { Comment(1, LiveId), Comment(2, OtherLiveId) },
            calendars: new[] { Calendar(3, LiveId), Calendar(4, OtherLiveId) });
        SetupLookup(factory, (LiveId, "Concert"), (OtherLiveId, "Festival"));

        var dashboard = await GetDashboardAsync(factory);

        Assert.Equal(new[] { 1, 2 }, Ids(dashboard, "myComments", "commentId"));
        Assert.Equal(new[] { 3, 4 }, Ids(dashboard, "myCalendars", "calendarId"));
        Assert.Equal(new[] { "Concert", "Festival" }, Titles(dashboard, "myComments"));
        Assert.Equal(new[] { "Concert", "Festival" }, Titles(dashboard, "myCalendars"));
    }

    [Fact]
    public async Task MalformedEventIdCountsAsDeleted()
    {
        using var factory = DashboardFactory(
            comments: new[] { Comment(1, LiveId), Comment(2, "not-an-id") },
            calendars: new[] { Calendar(3, LiveId), Calendar(4, "bad-id") });
        SetupLookup(factory, (LiveId, "Concert"));

        var dashboard = await GetDashboardAsync(factory);

        Assert.Equal(new[] { 1 }, Ids(dashboard, "myComments", "commentId"));
        Assert.Equal(new[] { 3 }, Ids(dashboard, "myCalendars", "calendarId"));
    }

    [Fact]
    public async Task DashboardIsEmptyWhenEveryEventIsDeleted()
    {
        using var factory = DashboardFactory(
            comments: new[] { Comment(1, DeletedId) },
            calendars: new[] { Calendar(2, OtherDeletedId) });
        SetupLookup(factory);

        var dashboard = await GetDashboardAsync(factory);

        Assert.Empty(dashboard.GetProperty("myComments").EnumerateArray());
        Assert.Empty(dashboard.GetProperty("myCalendars").EnumerateArray());
        Assert.Equal("Test", dashboard.GetProperty("user").GetProperty("first_name").GetString());
    }

    [Fact]
    public async Task CommentsAndCalendarsAreFilteredIndependently()
    {
        using var factory = DashboardFactory(
            comments: new[] { Comment(1, LiveId), Comment(2, DeletedId) },
            calendars: new[] { Calendar(3, OtherLiveId), Calendar(4, OtherDeletedId) });
        SetupLookup(factory, (LiveId, "Concert"), (OtherLiveId, "Festival"));

        var dashboard = await GetDashboardAsync(factory);

        Assert.Equal(new[] { 1 }, Ids(dashboard, "myComments", "commentId"));
        Assert.Equal(new[] { 3 }, Ids(dashboard, "myCalendars", "calendarId"));
    }

    [Fact]
    public async Task UserWithoutEntriesDoesNotCallEventCatalog()
    {
        using var factory = DashboardFactory(comments: Array.Empty<object>(), calendars: Array.Empty<object>());

        var dashboard = await GetDashboardAsync(factory);

        Assert.Empty(dashboard.GetProperty("myComments").EnumerateArray());
        Assert.Empty(dashboard.GetProperty("myCalendars").EnumerateArray());
        factory.EventCatalogClient.Verify(client => client.GetEventsByIdsAsync(
            It.IsAny<GetEventsByIdsRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task LookupGetsADeadline()
    {
        using var factory = DashboardFactory(comments: new[] { Comment(1, LiveId) }, calendars: Array.Empty<object>());
        DateTime? deadline = null;
        factory.EventCatalogClient.Setup(client => client.GetEventsByIdsAsync(
                It.IsAny<GetEventsByIdsRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Callback((GetEventsByIdsRequest _, Metadata? _, DateTime? d, CancellationToken _) => deadline = d)
            .Returns(() => new AsyncUnaryCall<GetEventsByIdsResponse>(Task.FromResult(new GetEventsByIdsResponse()),
                Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => new Metadata(), () => { }));

        await GetDashboardAsync(factory);

        Assert.NotNull(deadline);
        Assert.InRange(deadline.Value, DateTime.UtcNow, DateTime.UtcNow.AddMinutes(1));
    }

    [Fact]
    public async Task NonGrpcLookupFailureKeepsEveryEntry()
    {
        using var factory = DashboardFactory(
            comments: new[] { Comment(1, LiveId) },
            calendars: new[] { Calendar(2, DeletedId) });
        factory.EventCatalogClient.Setup(client => client.GetEventsByIdsAsync(
                It.IsAny<GetEventsByIdsRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Throws(new HttpRequestException("connection refused"));

        var dashboard = await GetDashboardAsync(factory);

        Assert.Equal(new[] { 1 }, Ids(dashboard, "myComments", "commentId"));
        Assert.Equal(new[] { 2 }, Ids(dashboard, "myCalendars", "calendarId"));
    }

    private static CustomWebApplicationFactory DashboardFactory(object[] comments, object[] calendars) => new()
    {
        SendDownstreamAsync = (request, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = request.RequestUri!.AbsolutePath switch
            {
                var path when path.Contains("UserEventCalendar") => JsonContent.Create(calendars),
                var path when path.Contains("UserComment") => JsonContent.Create(comments),
                _ => JsonContent.Create(new { user_id = "test-user", first_name = "Test", last_name = "User" })
            }
        })
    };

    private static object Comment(int id, string eventId) =>
        new { id, user_id = "test-user", event_id = eventId, comment = "Great", rating = 5 };

    private static object Calendar(int id, string eventId) =>
        new { id, user_id = "test-user", event_id = eventId, status = "Interested" };

    private static void SetupLookup(CustomWebApplicationFactory factory, params (string Id, string Title)[] events) =>
        factory.EventCatalogClient.Setup(client => client.GetEventsByIdsAsync(
                It.IsAny<GetEventsByIdsRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                var response = new GetEventsByIdsResponse();
                response.Events.AddRange(events.Select(e => new EventBasicInfoResponse { Id = e.Id, Title = e.Title }));
                return new AsyncUnaryCall<GetEventsByIdsResponse>(Task.FromResult(response), Task.FromResult(new Metadata()),
                    () => Status.DefaultSuccess, () => new Metadata(), () => { });
            });

    private static void SetupFailingLookup(CustomWebApplicationFactory factory, StatusCode failure) =>
        factory.EventCatalogClient.Setup(client => client.GetEventsByIdsAsync(
                It.IsAny<GetEventsByIdsRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .Returns(() => new AsyncUnaryCall<GetEventsByIdsResponse>(
                Task.FromException<GetEventsByIdsResponse>(new RpcException(new Status(failure, "down"))),
                Task.FromResult(new Metadata()), () => new Status(failure, "down"), () => new Metadata(), () => { }));

    private static async Task<JsonElement> GetDashboardAsync(CustomWebApplicationFactory factory)
    {
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "test-organizer");
        return await client.GetFromJsonAsync<JsonElement>("/api/aggregated/user-dashboard");
    }

    private static string?[] Titles(JsonElement dashboard, string list) =>
        dashboard.GetProperty(list).EnumerateArray().Select(e => e.GetProperty("eventTitle").GetString()).ToArray();

    private static int[] Ids(JsonElement dashboard, string list, string idProperty) =>
        dashboard.GetProperty(list).EnumerateArray().Select(e => e.GetProperty(idProperty).GetInt32()).ToArray();
}
