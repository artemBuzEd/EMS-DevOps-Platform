namespace BLL.DTOs.Responce;

public sealed record UserOverviewCounts(
    long TotalUsers, long TotalComments, long CommentsLast7Days, long OverduePendingComments);
