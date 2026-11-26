using DAL.UoW;

namespace BLL.Services;

public class AdminOverviewService(IUnitOfWork unitOfWork)
{
    public async Task<UserOverviewCounts> GetCountsAsync(CancellationToken cancellationToken)
    {
        // added_at is stored as a date. Include today and the six preceding UTC dates.
        var today = DateTime.UtcNow.Date;
        var firstDate = today.AddDays(-6);
        var tomorrow = today.AddDays(1);
        var totalUsers = await unitOfWork.UserProfileRepository.CountAsync(cancellationToken);
        var totalComments = await unitOfWork.UserCommentRepository.CountAsync(cancellationToken);
        var recentComments = await unitOfWork.UserCommentRepository.CountAsync(cancellationToken,
            comment => comment.added_at >= firstDate && comment.added_at < tomorrow);

        return new UserOverviewCounts(totalUsers, totalComments, recentComments);
    }
}

public sealed record UserOverviewCounts(long TotalUsers, long TotalComments, long CommentsLast7Days);
