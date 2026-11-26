using Application.Common.Interfaces;
using Domain.Interfaces;
using MediatR;

namespace Application.Events.Queries;

public sealed record EventOverviewCounts(long TotalEvents, long UpcomingEvents);

public sealed record GetEventOverviewCounts : IQuery<EventOverviewCounts>;

public class GetEventOverviewCountsHandler(IEventRepository eventRepository)
    : IRequestHandler<GetEventOverviewCounts, EventOverviewCounts>
{
    public async Task<EventOverviewCounts> Handle(GetEventOverviewCounts request, CancellationToken cancellationToken)
    {
        var (total, upcoming) = await eventRepository.GetOverviewCountsAsync(DateTime.UtcNow, cancellationToken);
        return new EventOverviewCounts(total, upcoming);
    }
}
