using BLL.DTOs.Request.UserComment;
using BLL.DTOs.Responce;
using BLL.Services.Contracts;
using DAL.Entities;
using DAL.Entities.HelpModels;
using DAL.UoW;
using Microsoft.Extensions.Logging;

namespace BLL.Services;

public class AdminCommentService(
    IUnitOfWork unitOfWork,
    IUserCommentService userComments,
    ILogger<AdminCommentService> logger) : IAdminCommentService
{
    public async Task<PagedResponse<AdminCommentResponse>> GetCommentsAsync(
        AdminCommentParameters parameters, CancellationToken cancellationToken)
    {
        var comments = await unitOfWork.UserCommentRepository.GetForAdminAsync(parameters, cancellationToken);
        var items = comments
            .Select(c => new AdminCommentResponse(c.id, c.user_id, c.user.first_name, c.user.last_name,
                c.event_id, c.comment, c.rating, c.added_at, c.status.ToString(), c.decision_reason_code,
                c.model_label, c.toxicity_score, c.hate_probability, c.model_version))
            .ToList();

        return new PagedResponse<AdminCommentResponse>(
            items, comments.TotalCount, comments.CurrentPage, comments.PageSize);
    }

    public Task<CommentModerationResult> RejectAsync(RejectCommentsRequest request, string actorId,
        CancellationToken cancellationToken) =>
        ChangeStatusAsync("Reject", request.Ids, [CommentStatus.Published, CommentStatus.InReview],
            CommentStatus.Rejected,
            actorId, request.ReasonCode, request.Note?.Trim(), cancellationToken);

    public Task<CommentModerationResult> ApproveAsync(ApproveCommentsRequest request, string actorId,
        CancellationToken cancellationToken) =>
        ChangeStatusAsync("Approve", request.Ids, [CommentStatus.InReview], CommentStatus.Published,
            actorId, null, null, cancellationToken);

    public Task<CommentModerationResult> RestoreAsync(int id, string actorId, CancellationToken cancellationToken) =>
        ChangeStatusAsync("Restore", [id], [CommentStatus.Rejected], CommentStatus.Published,
            actorId, null, null, cancellationToken);

    private async Task<CommentModerationResult> ChangeStatusAsync(
        string action, int[] ids, CommentStatus[] from, CommentStatus to, string actorId,
        string? reasonCode, string? note, CancellationToken cancellationToken)
    {
        var requestedIds = ids.Distinct().Order().ToArray();
        var changed = new HashSet<int>();
        var sampleDecision = to == CommentStatus.Rejected
            ? TrainingSampleDecision.Rejected
            : TrainingSampleDecision.Published;
        Dictionary<int, string> authors;
        var repository = unitOfWork.UserCommentRepository;

        await unitOfWork.BeginTransactionAsync(cancellationToken);
        try
        {
            var decidedAt = DateTime.UtcNow;
            foreach (var id in requestedIds)
            {
                if (await repository.SetModerationDecisionAsync(id, from, to, actorId, decidedAt,
                        reasonCode, note, cancellationToken))
                    changed.Add(id);
            }

            var comments = await repository.FindByCondition(c => requestedIds.Contains(c.id));
            authors = comments.ToDictionary(c => c.id, c => c.user_id);

            // Record the sample time after the comment rows are locked
            var recordedAt = DateTime.UtcNow;
            foreach (var comment in comments.Where(c => changed.Contains(c.id)))
            {
                await unitOfWork.TrainingSampleRepository.UpsertAdminDecisionAsync(
                    comment, sampleDecision, reasonCode, note, recordedAt, cancellationToken);
            }

            await unitOfWork.CommitTransactionAsync(cancellationToken);
        }
        catch
        {
            await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }

        var result = new CommentModerationResult(
            requestedIds.Where(changed.Contains).ToArray(),
            requestedIds.Where(id => !changed.Contains(id) && authors.ContainsKey(id)).ToArray(),
            requestedIds.Where(id => !authors.ContainsKey(id)).ToArray());

        foreach (var author in result.Changed.Select(id => authors[id]).Distinct())
            await userComments.InvalidateAuthorCommentsAsync(author);

        logger.LogInformation(
            "Admin {AdminId} performed {Action} on comments {@CommentIds} with reason {ReasonCode} and note {Note}. Changed {@Changed}, skipped {@Skipped}, not found {@NotFound}",
            actorId, action, requestedIds, reasonCode, note,
            result.Changed, result.Skipped, result.NotFound);

        return result;
    }
}
