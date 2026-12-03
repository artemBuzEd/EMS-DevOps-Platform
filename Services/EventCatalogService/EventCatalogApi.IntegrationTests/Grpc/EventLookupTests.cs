using Domain.Entities;
using Domain.ValueObjects;
using EventCatalogApi.IntegrationTests.Infrastructure;
using EventCatalogApi.Protos;
using Google.Protobuf;
using System.Buffers.Binary;
using System.Net.Http.Headers;

namespace EventCatalogApi.IntegrationTests.Grpc;

public class EventLookupTests
{
    [Fact]
    public async Task BatchReturnsExistingEventsAlongsideMissingAndMalformedIds()
    {
        using var factory = new CustomWebApplicationFactory();
        var start = DateTime.UtcNow.AddDays(1);
        var live = new Event("Concert", "Music", new EventDateRange(start, start.AddHours(2)),
            new Location("1 Main Street", "Kyiv", "Ukraine"), new EventCategory("Music", "Music events"),
            "organizer", "1", 100);
        await factory.Repository.AddAsync(live);
        using var client = factory.CreateClient();
        var request = new GetEventsByIdsRequest();
        request.EventIds.AddRange(new[] { live.Id, "650000000000000000000002", "malformed" });
        var body = request.ToByteArray();
        var frame = new byte[body.Length + 5];
        BinaryPrimitives.WriteInt32BigEndian(frame.AsSpan(1, 4), body.Length);
        body.CopyTo(frame, 5);
        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, "/events.EventCatalog/GetEventsByIds")
        {
            Version = new Version(2, 0),
            Content = new ByteArrayContent(frame)
        };
        httpRequest.Content.Headers.ContentType = new MediaTypeHeaderValue("application/grpc");

        using var httpResponse = await client.SendAsync(httpRequest);
        var bytes = await httpResponse.Content.ReadAsByteArrayAsync();
        var response = GetEventsByIdsResponse.Parser.ParseFrom(bytes, 5, bytes.Length - 5);

        var item = Assert.Single(response.Events);
        Assert.Equal(live.Id, item.Id);
        Assert.Equal("Concert", item.Title);
    }
}
