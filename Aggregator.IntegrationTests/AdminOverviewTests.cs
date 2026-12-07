using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Aggregator.IntegrationTests.Infrastructure;

namespace Aggregator.IntegrationTests;

public class AdminOverviewTests
{
    private const string OverviewPath = "/api/aggregated/admin/overview";

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("test-organizer", HttpStatusCode.Forbidden)]
    public async Task OverviewRequiresAnAdmin(string? token, HttpStatusCode expectedStatus)
    {
        using var factory = new CustomWebApplicationFactory();
        using var client = factory.CreateClient();
        if (token is not null)
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await client.GetAsync(OverviewPath);

        Assert.Equal(expectedStatus, response.StatusCode);
    }

    [Fact]
    public async Task AdminGetsCurrentCountsFromAllServicesInParallel()
    {
        var received = 0;
        var allServicesReached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var venueCount = 0;
        using var factory = new CustomWebApplicationFactory
        {
            SendDownstreamAsync = async (request, cancellationToken) =>
            {
                if (Interlocked.Increment(ref received) == 3)
                    allServicesReached.SetResult();

                await allServicesReached.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
                return CountResponse(request, venueCount);
            }
        };
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "test-admin");

        using var response = await client.GetAsync(OverviewPath);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var counts = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(12, counts.GetProperty("totalUsers").GetInt32());
        Assert.Equal(9, counts.GetProperty("totalEvents").GetInt32());
        Assert.Equal(3, counts.GetProperty("upcomingEvents").GetInt32());
        Assert.Equal(0, counts.GetProperty("totalVenues").GetInt32());
        Assert.Equal(21, counts.GetProperty("totalComments").GetInt32());
        Assert.Equal(4, counts.GetProperty("commentsLast7Days").GetInt32());
        Assert.Equal(5, counts.GetProperty("overduePendingComments").GetInt32());

        venueCount = 2;
        var refreshed = await client.GetFromJsonAsync<JsonElement>(OverviewPath);
        Assert.Equal(2, refreshed.GetProperty("totalVenues").GetInt32());
    }

    [Fact]
    public async Task UnavailableUserProfileServiceLeavesOnlyItsCountsUnknown()
    {
        using var factory = new CustomWebApplicationFactory
        {
            SendDownstreamAsync = (request, _) => Task.FromResult(
                request.RequestUri!.AbsolutePath == "/api/users/admin/overview-counts"
                    ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                    : CountResponse(request))
        };
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "test-admin");

        var counts = await client.GetFromJsonAsync<JsonElement>(OverviewPath);

        Assert.Equal(JsonValueKind.Null, counts.GetProperty("totalUsers").ValueKind);
        Assert.Equal(JsonValueKind.Null, counts.GetProperty("totalComments").ValueKind);
        Assert.Equal(JsonValueKind.Null, counts.GetProperty("commentsLast7Days").ValueKind);
        Assert.Equal(JsonValueKind.Null, counts.GetProperty("overduePendingComments").ValueKind);
        Assert.Equal(9, counts.GetProperty("totalEvents").GetInt32());
        Assert.Equal(3, counts.GetProperty("upcomingEvents").GetInt32());
        Assert.Equal(2, counts.GetProperty("totalVenues").GetInt32());
    }

    private static HttpResponseMessage CountResponse(HttpRequestMessage request, int venueCount = 2)
    {
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("Bearer test-admin", request.Headers.Authorization?.ToString());

        var counts = request.RequestUri!.AbsolutePath switch
        {
            "/api/users/admin/overview-counts" => (object)new
            {
                totalUsers = 12, totalComments = 21, commentsLast7Days = 4, overduePendingComments = 5
            },
            "/api/events/admin/overview-counts" => new { totalEvents = 9, upcomingEvents = 3 },
            "/api/venue/admin/overview-counts" => new { totalVenues = venueCount },
            _ => throw new InvalidOperationException($"Unexpected downstream URL: {request.RequestUri}")
        };
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(counts) };
    }
}
