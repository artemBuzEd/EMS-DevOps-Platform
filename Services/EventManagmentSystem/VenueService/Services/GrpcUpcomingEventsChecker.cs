using System.Globalization;
using EventCatalogApi.Protos;
using Grpc.Core;

namespace RegistrationService.Services;

internal sealed class GrpcUpcomingEventsChecker(EventCatalog.EventCatalogClient client) : IUpcomingEventsChecker
{
    public async Task<int?> CountByVenueAsync(int venueId, CancellationToken cancellationToken)
    {
        try
        {
            using var call = client.CountUpcomingEventsByVenueAsync(
                new CountUpcomingEventsByVenueRequest { VenueId = venueId.ToString(CultureInfo.InvariantCulture) },
                deadline: DateTime.UtcNow.AddSeconds(3), cancellationToken: cancellationToken);
            return (await call.ResponseAsync).Count;
        }
        catch (RpcException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return null;
        }
    }
}
