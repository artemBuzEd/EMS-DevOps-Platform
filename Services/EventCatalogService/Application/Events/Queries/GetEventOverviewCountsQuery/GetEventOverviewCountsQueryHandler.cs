using Application.DTOs;
using Domain.Interfaces;
using MediatR;

namespace Application.Events.Queries.GetEventOverviewCountsQuery;

public class GetEventOverviewCountsQueryHandler(IEventRepository eventRepository)
    : IRequestHandler<GetEventOverviewCountsQuery, EventOverviewCounts>
{
    public async Task<EventOverviewCounts> Handle(GetEventOverviewCountsQuery request, CancellationToken cancellationToken)
    {
        var (total, upcoming) = await eventRepository.GetOverviewCountsAsync(DateTime.UtcNow, cancellationToken);
        return new EventOverviewCounts(total, upcoming);
    }
}
