using Application.Common.Interfaces;

namespace Application.Events.Queries.CountUpcomingEventsByVenueQuery;

public sealed record CountUpcomingEventsByVenueQuery(string VenueId) : IQuery<int>;
