using Domain.Entities;
using Domain.ValueObjects;
using EventCatalogApi.IntegrationTests.Infrastructure;
using EventCatalogApi.Protos;
using Google.Protobuf;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace EventCatalogApi.IntegrationTests.Grpc;

public class UpcomingEventsByVenueTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly Method<CountUpcomingEventsByVenueRequest, CountUpcomingEventsByVenueResponse> CountMethod = new(
        MethodType.Unary, "events.EventCatalog", "CountUpcomingEventsByVenue",
        Marshallers.Create(request => request.ToByteArray(), CountUpcomingEventsByVenueRequest.Parser.ParseFrom),
        Marshallers.Create(response => response.ToByteArray(), CountUpcomingEventsByVenueResponse.Parser.ParseFrom));

    [Fact]
    public async Task EmptyCatalogReturnsZero()
    {
        using var factory = new CustomWebApplicationFactory();

        Assert.Equal(0, await CountEventsAtVenue(factory));
    }

    [Theory]
    [InlineData("3", -2, -1, 0)]
    [InlineData("3", -1, 1, 1)]
    [InlineData("3", 1, 2, 1)]
    [InlineData(" 3", 1, 2, 1)]
    [InlineData("03", 1, 2, 1)]
    [InlineData("4", 1, 2, 0)]
    [InlineData("3", -1, 0, 0)]
    public async Task CountsOnlyEventsAtTheVenueThatEndAfterNow(string venueId, int startHours, int endHours, int expected)
    {
        using var factory = new CustomWebApplicationFactory();
        var dateRange = new EventDateRange(Now.UtcDateTime.AddHours(startHours), Now.UtcDateTime.AddHours(endHours));
        await factory.Repository.AddAsync(new Event("Concert", "Music", dateRange,
            new Location("1 Main Street", "Kyiv", "Ukraine"), new EventCategory("Music", "Music events"),
            "organizer", venueId, 100));

        Assert.Equal(expected, await CountEventsAtVenue(factory));
    }

    private static async Task<int> CountEventsAtVenue(CustomWebApplicationFactory factory)
    {
        using var timedFactory = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<TimeProvider>(new FixedTimeProvider())));
        using var client = timedFactory.CreateClient();
        using var channel = GrpcChannel.ForAddress(client.BaseAddress!, new GrpcChannelOptions { HttpClient = client });
        using var call = channel.CreateCallInvoker().AsyncUnaryCall(CountMethod, null, new CallOptions(),
            new CountUpcomingEventsByVenueRequest { VenueId = "3" });
        return (await call.ResponseAsync).Count;
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
