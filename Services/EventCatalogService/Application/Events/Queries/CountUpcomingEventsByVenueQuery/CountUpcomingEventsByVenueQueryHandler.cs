using Domain.Interfaces;
using MediatR;

namespace Application.Events.Queries.CountUpcomingEventsByVenueQuery;

public sealed class CountUpcomingEventsByVenueQueryHandler(IEventRepository eventRepository, TimeProvider timeProvider)
    : IRequestHandler<CountUpcomingEventsByVenueQuery, int>
{
    public Task<int> Handle(CountUpcomingEventsByVenueQuery request, CancellationToken cancellationToken) =>
        eventRepository.CountUpcomingEventsByVenueAsync(request.VenueId, timeProvider.GetUtcNow().UtcDateTime, cancellationToken);
}
