using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Aggregator.IntegrationTests.Infrastructure;
using EventCatalogApi.Protos;
using Grpc.Core;
using Moq;

namespace Aggregator.IntegrationTests;

public class AdminCommentsTests
{
    private const string CommentsPath = "/api/aggregated/admin/comments";
    private const string LiveEventId = "650000000000000000000001";
    private const string DeletedEventId = "650000000000000000000002";

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("test-organizer", HttpStatusCode.Forbidden)]
    public async Task CommentsRequireAnAdmin(string? token, HttpStatusCode expectedStatus)
    {
        using var factory = new CustomWebApplicationFactory();
        using var client = factory.CreateClient();
        if (token is not null)
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await client.GetAsync(CommentsPath);

        Assert.Equal(expectedStatus, response.StatusCode);
    }

    [Fact]
    public async Task AdminGetsCommentsWithTitlesAndDeletedEventsMarked()
    {
        const string query = "?search=a%26b%20c&rating=3&page=2&pageSize=2";
        using var factory = new CustomWebApplicationFactory
        {
            SendDownstreamAsync = (request, _) =>
            {
                Assert.Equal(HttpMethod.Get, request.Method);
                Assert.Equal("Bearer test-admin", request.Headers.Authorization?.ToString());
                Assert.Equal("/api/users/admin/comments", request.RequestUri!.AbsolutePath);
                Assert.Equal(query, request.RequestUri.Query);
                return Task.FromResult(CommentPage(LiveEventId, DeletedEventId, LiveEventId));
            }
        };
        string[]? requestedIds = null;
        SetupTitles(factory, request =>
        {
            requestedIds = request.EventIds.ToArray();
            return Task.FromResult(Titles((LiveEventId, "Jazz Night")));
        });
        using var client = AdminClient(factory);

        using var response = await client.GetAsync(CommentsPath + query);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal(new[] { LiveEventId, DeletedEventId }, requestedIds);
        var page = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(7, page.GetProperty("totalCount").GetInt32());
        Assert.Equal(2, page.GetProperty("page").GetInt32());
        Assert.Equal(3, page.GetProperty("pageSize").GetInt32());

        var items = page.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(new[] { 1, 2, 3 }, items.Select(item => item.GetProperty("id").GetInt32()));
        AssertEvent(items[0], "Jazz Night", "Found");
        AssertEvent(items[1], null, "Deleted");
        AssertEvent(items[2], "Jazz Night", "Found");

        Assert.Equal("author-1", items[0].GetProperty("authorId").GetString());
        Assert.Equal("Olena", items[0].GetProperty("authorFirstName").GetString());
        Assert.Equal("Koval", items[0].GetProperty("authorLastName").GetString());
        Assert.Equal(LiveEventId, items[0].GetProperty("eventId").GetString());
        Assert.Equal("<b>Comment 1</b>", items[0].GetProperty("text").GetString());
        Assert.Equal(4, items[0].GetProperty("rating").GetInt32());
        Assert.Equal(new DateTime(2026, 3, 2), items[0].GetProperty("addedAt").GetDateTime());
        Assert.Equal("Published", items[0].GetProperty("status").GetString());
    }

    [Fact]
    public async Task RejectedStatusFilterAndRowsArePreserved()
    {
        const string query = "?status=Rejected&pageSize=1";
        using var factory = new CustomWebApplicationFactory
        {
            SendDownstreamAsync = (request, _) =>
            {
                Assert.Equal("/api/users/admin/comments" + query, request.RequestUri!.PathAndQuery);
                return Task.FromResult(CommentPageWithStatus("Rejected", LiveEventId));
            }
        };
        SetupTitles(factory, _ => Task.FromResult(Titles((LiveEventId, "Jazz Night"))));
        using var client = AdminClient(factory);

        var page = await client.GetFromJsonAsync<JsonElement>(CommentsPath + query);

        Assert.Equal(7, page.GetProperty("totalCount").GetInt32());
        var item = Assert.Single(page.GetProperty("items").EnumerateArray());
        Assert.Equal("Rejected", item.GetProperty("status").GetString());
        AssertEvent(item, "Jazz Night", "Found");
    }

    [Fact]
    public async Task SortAndTheModelsVerdictPassThrough()
    {
        const string query = "?status=InReview&sort=oldest";
        using var factory = new CustomWebApplicationFactory
        {
            SendDownstreamAsync = (request, _) =>
            {
                Assert.Equal("/api/users/admin/comments" + query, request.RequestUri!.PathAndQuery);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent($$"""
                        {"totalCount":2,"page":1,"pageSize":20,"items":[
                          {"id":1,"authorId":"a","authorFirstName":"Olena","authorLastName":"Koval",
                           "eventId":"{{LiveEventId}}","text":"Rude","rating":1,"addedAt":"2026-03-02T00:00:00",
                           "status":"InReview","version":3,"reasonCode":null,"modelLabel":"offensive","toxicityScore":0.9,
                           "hateProbability":0.05,"modelVersion":"toxicity-v1"},
                          {"id":2,"authorId":"b","authorFirstName":"Ivan","authorLastName":"Bondar",
                           "eventId":"{{LiveEventId}}","text":"Fine","rating":5,"addedAt":"2026-03-02T00:00:00",
                           "status":"Published","version":1,"reasonCode":null,"modelLabel":null,"toxicityScore":null,
                           "hateProbability":null,"modelVersion":null}]}
                        """, Encoding.UTF8, "application/json")
                });
            }
        };
        SetupTitles(factory, _ => Task.FromResult(Titles((LiveEventId, "Jazz Night"))));
        using var client = AdminClient(factory);

        var page = await client.GetFromJsonAsync<JsonElement>(CommentsPath + query);

        var items = page.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal("offensive", items[0].GetProperty("modelLabel").GetString());
        Assert.Equal(0.9, items[0].GetProperty("toxicityScore").GetDouble());
        Assert.Equal(0.05, items[0].GetProperty("hateProbability").GetDouble());
        Assert.Equal("toxicity-v1", items[0].GetProperty("modelVersion").GetString());
        Assert.Equal(new[] { 3, 1 }, items.Select(item => item.GetProperty("version").GetInt32()));
        foreach (var field in new[] { "modelLabel", "toxicityScore", "hateProbability", "modelVersion" })
            Assert.Equal(JsonValueKind.Null, items[1].GetProperty(field).ValueKind);
    }

    [Fact]
    public async Task EventCatalogDownStillListsCommentsAndMarksNoneDeleted()
    {
        using var factory = new CustomWebApplicationFactory
        {
            SendDownstreamAsync = (_, _) => Task.FromResult(CommentPage(LiveEventId, DeletedEventId, "malformed"))
        };
        SetupTitles(factory, _ => Task.FromException<GetEventsByIdsResponse>(
            new RpcException(new Status(StatusCode.Unavailable, "EventCatalog is down"))));
        using var client = AdminClient(factory);

        var page = await client.GetFromJsonAsync<JsonElement>(CommentsPath);

        var items = page.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(3, items.Length);
        AssertEvent(items[0], null, "Unknown");
        AssertEvent(items[1], null, "Unknown");
        AssertEvent(items[2], null, "Deleted");
        Assert.Equal(7, page.GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task MalformedEventIdDoesNotHideTheOtherTitles()
    {
        using var factory = new CustomWebApplicationFactory
        {
            SendDownstreamAsync = (_, _) => Task.FromResult(CommentPage("not-an-event-id", LiveEventId))
        };
        string[]? requestedIds = null;
        SetupTitles(factory, request =>
        {
            requestedIds = request.EventIds.ToArray();
            return Task.FromResult(Titles((LiveEventId, "Jazz Night")));
        });
        using var client = AdminClient(factory);

        var page = await client.GetFromJsonAsync<JsonElement>(CommentsPath);

        Assert.Equal(new[] { LiveEventId }, requestedIds);
        var items = page.GetProperty("items").EnumerateArray().ToArray();
        AssertEvent(items[0], null, "Deleted");
        AssertEvent(items[1], "Jazz Night", "Found");
    }

    [Fact]
    public async Task EmptyPageDoesNotAskEventCatalog()
    {
        using var factory = new CustomWebApplicationFactory
        {
            SendDownstreamAsync = (_, _) => Task.FromResult(CommentPage())
        };
        using var client = AdminClient(factory);

        var page = await client.GetFromJsonAsync<JsonElement>(CommentsPath);

        Assert.Equal(0, page.GetProperty("items").GetArrayLength());
        factory.EventCatalogClient.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "{}", HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Unauthorized, "{}", HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden, "{}", HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.ServiceUnavailable, "{}", HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.OK, "{}", HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.OK, "not json", HttpStatusCode.ServiceUnavailable)]
    public async Task UnreadableCommentListIsNeverReportedAsEmpty(
        HttpStatusCode downstreamStatus, string body, HttpStatusCode expectedStatus)
    {
        using var factory = new CustomWebApplicationFactory
        {
            SendDownstreamAsync = (_, _) => Task.FromResult(new HttpResponseMessage(downstreamStatus)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            })
        };
        using var client = AdminClient(factory);

        using var response = await client.GetAsync(CommentsPath);

        Assert.Equal(expectedStatus, response.StatusCode);
    }

    private static HttpClient AdminClient(CustomWebApplicationFactory factory)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "test-admin");
        return client;
    }

    private static HttpResponseMessage CommentPage(params string[] eventIds) =>
        CommentPageWithStatus("Published", eventIds);

    private static HttpResponseMessage CommentPageWithStatus(string status, params string[] eventIds) => new(HttpStatusCode.OK)
    {
        Content = JsonContent.Create(new
        {
            items = eventIds.Select((eventId, index) => new
            {
                id = index + 1,
                authorId = $"author-{index + 1}",
                authorFirstName = "Olena",
                authorLastName = "Koval",
                eventId,
                text = $"<b>Comment {index + 1}</b>",
                rating = 4,
                addedAt = new DateTime(2026, 3, 2),
                status,
                version = 1
            }),
            totalCount = eventIds.Length == 0 ? 0 : 7,
            page = 2,
            pageSize = 3
        })
    };

    private static void SetupTitles(
        CustomWebApplicationFactory factory,
        Func<GetEventsByIdsRequest, Task<GetEventsByIdsResponse>> respond)
    {
        factory.EventCatalogClient
            .Setup(client => client.GetEventsByIdsAsync(
                It.IsAny<GetEventsByIdsRequest>(), It.IsAny<Metadata>(), It.IsAny<DateTime?>(),
                It.IsAny<CancellationToken>()))
            .Returns((GetEventsByIdsRequest request, Metadata _, DateTime? _, CancellationToken _) =>
                new AsyncUnaryCall<GetEventsByIdsResponse>(
                    respond(request), Task.FromResult(new Metadata()),
                    () => Status.DefaultSuccess, () => new Metadata(), () => { }));
    }

    private static GetEventsByIdsResponse Titles(params (string Id, string Title)[] events)
    {
        var response = new GetEventsByIdsResponse();
        response.Events.AddRange(events.Select(e => new EventBasicInfoResponse { Id = e.Id, Title = e.Title }));
        return response;
    }

    private static void AssertEvent(JsonElement item, string? title, string state)
    {
        Assert.Equal(title, item.GetProperty("eventTitle").GetString());
        Assert.Equal(state, item.GetProperty("eventState").GetString());
    }
}
