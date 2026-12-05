using Application.DTOs;
using Domain.Helpers;
using Domain.Interfaces;
using Mapster;
using MediatR;

namespace Application.Events.Queries.GetAdminEventsQuery;

public class GetAdminEventsQueryHandler(IEventRepository eventRepository)
    : IRequestHandler<GetAdminEventsQuery, PagedResult<AdminEventDto>>
{
    public async Task<PagedResult<AdminEventDto>> Handle(GetAdminEventsQuery request, CancellationToken cancellationToken)
    {
        var events = await eventRepository.GetAdminEventsAsync(
            NullIfBlank(request.Search),
            NullIfBlank(request.CategoryName),
            NullIfBlank(request.OrganizerId),
            request.Page,
            request.PageSize,
            cancellationToken);
        return events.Adapt<PagedResult<AdminEventDto>>();
    }

    private static string? NullIfBlank(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }
}
