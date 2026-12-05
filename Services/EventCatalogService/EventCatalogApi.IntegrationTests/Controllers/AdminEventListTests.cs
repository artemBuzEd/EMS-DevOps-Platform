using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using Domain.Entities;
using Domain.ValueObjects;
using EventCatalogApi.IntegrationTests.Infrastructure;

namespace EventCatalogApi.IntegrationTests.Controllers;

public class AdminEventListTests
{
    private const string ListPath = "/api/events/admin";

    [Theory]
    [InlineData(false, HttpStatusCode.Unauthorized)]
    [InlineData(true, HttpStatusCode.Forbidden)]
    public async Task ListRequiresAnAdmin(bool signedIn, HttpStatusCode expectedStatus)
    {
        using var factory = new CustomWebApplicationFactory();
        using var client = factory.CreateClient();
        if (signedIn)
            client.DefaultRequestHeaders.Add("X-Test-Roles", "organizer");
        else
            client.DefaultRequestHeaders.Authorization = null;

        using var response = await client.GetAsync(ListPath);

        Assert.Equal(expectedStatus, response.StatusCode);
    }

    [Fact]
    public async Task RowsCarryTheFieldsTheAdminPageShows()
    {
        using var factory = new CustomWebApplicationFactory();
        var start = new DateTime(2030, 5, 1, 18, 0, 0, DateTimeKind.Utc);
        var end = new DateTime(2030, 5, 1, 21, 0, 0, DateTimeKind.Utc);
        var created = new DateTime(2029, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var concert = await AddEvent(factory, title: "Spring Concert", category: "Music", organizerId: "org-1",
            start: start, end: end, created: created);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(ListPath);
        var page = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Contains("no-store", response.Headers.CacheControl?.ToString());
        Assert.Equal(1, page.GetProperty("totalCount").GetInt32());
        Assert.Equal(1, page.GetProperty("page").GetInt32());
        Assert.Equal(20, page.GetProperty("pageSize").GetInt32());
        var row = Assert.Single(page.GetProperty("items").EnumerateArray());
        Assert.Equal(concert.Id, row.GetProperty("id").GetString());
        Assert.Equal("Spring Concert", row.GetProperty("title").GetString());
        Assert.Equal("Music", row.GetProperty("categoryName").GetString());
        Assert.Equal("org-1", row.GetProperty("organizerId").GetString());
        Assert.Equal(start, row.GetProperty("startDate").GetDateTime().ToUniversalTime());
        Assert.Equal(end, row.GetProperty("endDate").GetDateTime().ToUniversalTime());
        Assert.Equal("1 Main Street, Kyiv, Ukraine", row.GetProperty("fullLocation").GetString());
        Assert.Equal(created, row.GetProperty("createdAt").GetDateTime().ToUniversalTime());
    }

    [Fact]
    public async Task NewestEventsComeFirstAndTiesBreakById()
    {
        using var factory = new CustomWebApplicationFactory();
        await AddEvent(factory, title: "Old", created: new DateTime(2029, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        await AddEvent(factory, title: "Tie B", created: new DateTime(2029, 6, 1, 0, 0, 0, DateTimeKind.Utc),
            id: "650000000000000000000002");
        await AddEvent(factory, title: "Newest", created: new DateTime(2029, 12, 1, 0, 0, 0, DateTimeKind.Utc));
        await AddEvent(factory, title: "Tie A", created: new DateTime(2029, 6, 1, 0, 0, 0, DateTimeKind.Utc),
            id: "650000000000000000000001");
        using var client = factory.CreateClient();

        var titles = await Titles(client, ListPath);

        Assert.Equal(new[] { "Newest", "Tie A", "Tie B", "Old" }, titles);
    }

    [Fact]
    public async Task PagesCoverEveryEventOnceAndReportTheSameTotal()
    {
        using var factory = new CustomWebApplicationFactory();
        var created = new DateTime(2029, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        for (var i = 1; i <= 5; i++)
            await AddEvent(factory, title: $"Event {i}", created: created.AddDays(i));
        using var client = factory.CreateClient();

        var first = await client.GetFromJsonAsync<JsonElement>($"{ListPath}?page=1&pageSize=2");
        var second = await client.GetFromJsonAsync<JsonElement>($"{ListPath}?page=2&pageSize=2");
        var last = await client.GetFromJsonAsync<JsonElement>($"{ListPath}?page=3&pageSize=2");

        Assert.All(new[] { first, second, last }, p => Assert.Equal(5, p.GetProperty("totalCount").GetInt32()));
        Assert.Equal(2, second.GetProperty("page").GetInt32());
        Assert.Equal(2, second.GetProperty("pageSize").GetInt32());
        Assert.Equal(new[] { "Event 5", "Event 4" }, TitlesOf(first));
        Assert.Equal(new[] { "Event 3", "Event 2" }, TitlesOf(second));
        Assert.Equal(new[] { "Event 1" }, TitlesOf(last));
    }

    [Theory]
    [InlineData("page=0")]
    [InlineData("page=-1")]
    [InlineData("page=abc")]
    [InlineData("page=21474837")]
    [InlineData("pageSize=0")]
    [InlineData("pageSize=-5")]
    [InlineData("pageSize=101")]
    [InlineData("pageSize=many")]
    public async Task InvalidPagingIsRejected(string query)
    {
        using var factory = new CustomWebApplicationFactory();
        await AddEvent(factory);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync($"{ListPath}?{query}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PageSizeOfOneHundredIsAllowed()
    {
        using var factory = new CustomWebApplicationFactory();
        await AddEvent(factory);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync($"{ListPath}?pageSize=100");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task EmptyValuesMeanNoFilter()
    {
        using var factory = new CustomWebApplicationFactory();
        await AddEvent(factory, title: "Concert", category: "Music", organizerId: "org-1");
        await AddEvent(factory, title: "Workshop", category: "Tech", organizerId: "org-2");
        using var client = factory.CreateClient();

        var page = await client.GetFromJsonAsync<JsonElement>(
            $"{ListPath}?search=&category=&organizerId=&page=&pageSize=");

        Assert.Equal(2, page.GetProperty("totalCount").GetInt32());
        Assert.Equal(1, page.GetProperty("page").GetInt32());
        Assert.Equal(2, TitlesOf(page).Length);
    }

    [Fact]
    public async Task SearchMatchesTitleAndDescriptionIgnoringCaseAndSurroundingSpaces()
    {
        using var factory = new CustomWebApplicationFactory();
        await AddEvent(factory, title: "Jazz Night", description: "Live music");
        await AddEvent(factory, title: "Workshop", description: "Learn JAZZ piano");
        await AddEvent(factory, title: "Marathon", description: "Run through the city");
        using var client = factory.CreateClient();

        var titles = await Titles(client, $"{ListPath}?search=%20jazz%20");

        Assert.Equal(new[] { "Jazz Night", "Workshop" }, titles.Order());
    }

    [Fact]
    public async Task SearchTreatsRegexCharactersAsPlainText()
    {
        using var factory = new CustomWebApplicationFactory();
        await AddEvent(factory, title: "Version 1.0 launch", description: "d");
        await AddEvent(factory, title: "Version 1x0 launch", description: "d");
        await AddEvent(factory, title: "Q&A (live) *special*", description: "d");
        await AddEvent(factory, title: "Plain event", description: "d");
        using var client = factory.CreateClient();

        Assert.Equal(new[] { "Version 1.0 launch" }, await Titles(client, $"{ListPath}?search=1.0"));
        Assert.Equal(new[] { "Q&A (live) *special*" }, await Titles(client, $"{ListPath}?search={Uri.EscapeDataString("(live)")}"));
        Assert.Equal(new[] { "Q&A (live) *special*" }, await Titles(client, $"{ListPath}?search={Uri.EscapeDataString("*special*")}"));
        Assert.Empty(await Titles(client, $"{ListPath}?search={Uri.EscapeDataString(".*")}"));
        Assert.Equal(new[] { "Q&A (live) *special*" }, await Titles(client, $"{ListPath}?search={Uri.EscapeDataString("(")}"));
    }

    [Fact]
    public async Task CategoryFilterMatchesTheExactName()
    {
        using var factory = new CustomWebApplicationFactory();
        await AddEvent(factory, title: "Gig", category: "Music");
        await AddEvent(factory, title: "Festival", category: "Music Festival");
        await AddEvent(factory, title: "Meetup", category: "Tech");
        using var client = factory.CreateClient();

        Assert.Equal(new[] { "Gig" }, await Titles(client, $"{ListPath}?category=Music"));
        Assert.Empty(await Titles(client, $"{ListPath}?category=music"));
    }

    [Fact]
    public async Task OrganizerFilterMatchesTheExactId()
    {
        using var factory = new CustomWebApplicationFactory();
        await AddEvent(factory, title: "Mine", organizerId: "org-1");
        await AddEvent(factory, title: "Theirs", organizerId: "org-10");
        using var client = factory.CreateClient();

        Assert.Equal(new[] { "Mine" }, await Titles(client, $"{ListPath}?organizerId=org-1"));
    }

    [Fact]
    public async Task FiltersCombineAndTheTotalCountsOnlyMatches()
    {
        using var factory = new CustomWebApplicationFactory();
        var created = new DateTime(2029, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        await AddEvent(factory, title: "Rock night", category: "Music", organizerId: "org-1", created: created.AddDays(1));
        await AddEvent(factory, title: "Rock talk", category: "Tech", organizerId: "org-1", created: created.AddDays(2));
        await AddEvent(factory, title: "Rock fest", category: "Music", organizerId: "org-2", created: created.AddDays(3));
        await AddEvent(factory, title: "Rock opera", category: "Music", organizerId: "org-1", created: created.AddDays(4));
        await AddEvent(factory, title: "Jazz night", category: "Music", organizerId: "org-1", created: created.AddDays(5));
        using var client = factory.CreateClient();

        var page = await client.GetFromJsonAsync<JsonElement>(
            $"{ListPath}?search=rock&category=Music&organizerId=org-1&page=2&pageSize=1");

        Assert.Equal(2, page.GetProperty("totalCount").GetInt32());
        Assert.Equal(new[] { "Rock night" }, TitlesOf(page));
    }

    [Fact]
    public async Task PublicEventByIdStillWorksAnonymously()
    {
        using var factory = new CustomWebApplicationFactory();
        var concert = await AddEvent(factory, title: "Concert");
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = null;

        var @event = await client.GetFromJsonAsync<JsonElement>($"/api/events/{concert.Id}");

        Assert.Equal("Concert", @event.GetProperty("title").GetString());
    }

    private static async Task<string[]> Titles(HttpClient client, string path) =>
        TitlesOf(await client.GetFromJsonAsync<JsonElement>(path));

    private static string[] TitlesOf(JsonElement page) =>
        page.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("title").GetString()!).ToArray();

    private static async Task<Event> AddEvent(
        CustomWebApplicationFactory factory,
        string title = "Concert",
        string description = "A concert at the main hall",
        string category = "Music",
        string organizerId = "organizer-1",
        DateTime? start = null,
        DateTime? end = null,
        DateTime? created = null,
        string? id = null)
    {
        var from = start ?? DateTime.UtcNow.AddDays(1);
        var @event = new Event(title, description, new EventDateRange(from, end ?? from.AddHours(2)),
            new Location("1 Main Street", "Kyiv", "Ukraine"), new EventCategory(category, $"{category} events"),
            organizerId, "1", 100);
        if (id is not null)
            SetBaseProperty(@event, nameof(Event.Id), id);
        if (created is not null)
            SetBaseProperty(@event, nameof(Event.CreatedAt), created.Value);
        await factory.Repository.AddAsync(@event);
        return @event;
    }

    private static void SetBaseProperty(Event @event, string name, object value) =>
        typeof(Domain.BaseEntity).GetProperty(name, BindingFlags.Instance | BindingFlags.Public)!
            .SetValue(@event, value);
}
