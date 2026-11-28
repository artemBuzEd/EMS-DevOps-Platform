using Application.Common.Interfaces;
using Application.DTOs;

namespace Application.Events.Queries.GetEventOverviewCountsQuery;

public sealed record GetEventOverviewCountsQuery : IQuery<EventOverviewCounts>;
