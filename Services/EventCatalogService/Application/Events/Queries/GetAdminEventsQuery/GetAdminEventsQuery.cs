using Application.Common.Interfaces;
using Application.DTOs;
using Domain.Helpers;

namespace Application.Events.Queries.GetAdminEventsQuery;

public record GetAdminEventsQuery(
    string? Search,
    string? CategoryName,
    string? OrganizerId,
    int Page,
    int PageSize
    ) : IQuery<PagedResult<AdminEventDto>>;
