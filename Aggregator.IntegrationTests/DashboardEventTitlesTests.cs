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
}
