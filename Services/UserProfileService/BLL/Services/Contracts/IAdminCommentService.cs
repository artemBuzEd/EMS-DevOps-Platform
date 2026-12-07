using BLL.DTOs.Request.UserComment;
using BLL.DTOs.Responce;
using DAL.Entities.HelpModels;

namespace BLL.Services.Contracts;

public interface IAdminCommentService
{
    Task<PagedResponse<AdminCommentResponse>> GetCommentsAsync(
        AdminCommentParameters parameters, CancellationToken cancellationToken);

    Task<CommentModerationResult> RejectAsync(RejectCommentsRequest request, string actorId,
        CancellationToken cancellationToken);
    Task<CommentModerationResult> ApproveAsync(ApproveCommentsRequest request, string actorId,
        CancellationToken cancellationToken);
    Task<CommentModerationResult> RestoreAsync(int id, int version, string actorId,
        CancellationToken cancellationToken);
    Task<CommentModerationResult> RetryAsync(RetryCommentsRequest request, string actorId,
        CancellationToken cancellationToken);
    Task<CommentModerationResult> ReleaseAsync(ReleaseCommentsRequest request, string actorId,
        CancellationToken cancellationToken);
}
