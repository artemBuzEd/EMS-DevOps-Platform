namespace RegistrationService.Services;

public interface IUpcomingEventsChecker
{
    Task<int?> CountByVenueAsync(int venueId, CancellationToken cancellationToken);
}
