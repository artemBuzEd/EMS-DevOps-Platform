namespace Aggregator.DTOs;

public sealed record AdminOverviewResponse(
    long? TotalUsers, long? TotalEvents, long? UpcomingEvents, long? TotalVenues, long? TotalComments, long? CommentsLast7Days,
    long? OverduePendingComments);
