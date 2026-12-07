using BLL.DTOs.Request.UserComment;
using BLL.DTOs.Responce;
using BLL.Moderation;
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
                c.event_id, c.comment, c.rating, c.added_at, c.status.ToString(), c.version,
                c.decision_reason_code,
                c.model_label, c.toxicity_score, c.hate_probability, c.model_version))
            .ToList();

        return new PagedResponse<AdminCommentResponse>(
            items, comments.TotalCount, comments.CurrentPage, comments.PageSize);
    }

    public Task<CommentModerationResult> RejectAsync(RejectCommentsRequest request, string actorId,
        CancellationToken cancellationToken) =>
        ChangeStatusAsync("Reject", request.Items, [CommentStatus.Published, CommentStatus.InReview],
            CommentStatus.Rejected,
            actorId, request.ReasonCode, request.Note?.Trim(), cancellationToken);

    public Task<CommentModerationResult> ApproveAsync(ApproveCommentsRequest request, string actorId,
        CancellationToken cancellationToken) =>
        ChangeStatusAsync("Approve", request.Items, [CommentStatus.InReview], CommentStatus.Published,
            actorId, null, null, cancellationToken);

    public Task<CommentModerationResult> RestoreAsync(int id, int version, string actorId,
        CancellationToken cancellationToken) =>
        ChangeStatusAsync("Restore", [new CommentVersion(id, version)], [CommentStatus.Rejected],
            CommentStatus.Published, actorId, null, null, cancellationToken);

    public Task<CommentModerationResult> ReleaseAsync(ReleaseCommentsRequest request, string actorId,
        CancellationToken cancellationToken) =>
        ChangeStatusAsync("Release", request.Items, [CommentStatus.Pending], CommentStatus.Published,
            actorId, null, null, cancellationToken, isRelease: true);

    public Task<CommentModerationResult> RetryAsync(RetryCommentsRequest request, string actorId,
        CancellationToken cancellationToken)
    {
        var requestedAt = DateTime.UtcNow;
        return RunAsync("Retry", request.Ids.Distinct().Order().ToArray(), actorId, RetryOneAsync,
            _ => Task.CompletedTask, cancellationToken);

        async Task<bool> RetryOneAsync(int id)
        {
            if (!await unitOfWork.UserCommentRepository.LockPendingAsync(id, cancellationToken))
                return false;

            // loaded after the lock so the request carries the text that will be scored
            var comment = await unitOfWork.UserCommentRepository.GetByIdAsync(id);
            comment.StartModerationAttempt();
            unitOfWork.ModerationRepository.AddRequest(
                ModerationRequests.For(comment, correlationId: null, requestedAt));
            await unitOfWork.CompleteAsync(cancellationToken);
            return true;
        }
    }

    private Task<CommentModerationResult> ChangeStatusAsync(
        string action, CommentVersion[] items, CommentStatus[] from, CommentStatus to, string actorId,
        string? reasonCode, string? note, CancellationToken cancellationToken, bool isRelease = false)
    {
        // an id sent twice counts at its oldest version
        var versions = items.GroupBy(item => item.Id)
            .ToDictionary(group => group.Key, group => group.Min(item => item.Version));
        var sampleDecision = to == CommentStatus.Rejected
            ? TrainingSampleDecision.Rejected
            : TrainingSampleDecision.Published;
        var decidedAt = DateTime.UtcNow;

        return RunAsync(action, versions.Keys.Order().ToArray(), actorId,
            id => unitOfWork.UserCommentRepository.SetModerationDecisionAsync(id, versions[id], from, to,
                actorId, decidedAt, reasonCode, note, endsAttempt: isRelease, cancellationToken),
            async comments =>
            {
                // releasing is not a judgement of the content
                if (isRelease)
                    return;

                // Record the sample time after the comment rows are locked
                var recordedAt = DateTime.UtcNow;
                foreach (var comment in comments)
                {
                    await unitOfWork.TrainingSampleRepository.UpsertAdminDecisionAsync(
                        comment, sampleDecision, reasonCode, note, recordedAt, cancellationToken);
                }
            },
            cancellationToken, versions, reasonCode, note);
    }

    // changes each comment and follows up on the changed ones in one transaction
    private async Task<CommentModerationResult> RunAsync(
        string action, int[] requestedIds, string actorId,
        Func<int, Task<bool>> change, Func<IReadOnlyList<UserComment>, Task> followUp,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<int, int>? versions = null, string? reasonCode = null, string? note = null)
    {
        var changed = new HashSet<int>();
        Dictionary<int, UserComment> found;

        await unitOfWork.BeginTransactionAsync(cancellationToken);
        try
        {
            foreach (var id in requestedIds)
            {
                if (await change(id))
                    changed.Add(id);
            }

            var comments = await unitOfWork.UserCommentRepository.FindByCondition(c => requestedIds.Contains(c.id));
            found = comments.ToDictionary(c => c.id);
            await followUp(comments.Where(c => changed.Contains(c.id)).ToList());

            await unitOfWork.CommitTransactionAsync(cancellationToken);
        }
        catch
        {
            await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }

        var stale = requestedIds
            .Where(id => !changed.Contains(id) && versions is not null
                         && found.TryGetValue(id, out var c) && c.version != versions[id])
            .ToArray();
        var result = new CommentModerationResult(
            requestedIds.Where(changed.Contains).ToArray(),
            requestedIds.Where(id => !changed.Contains(id) && found.ContainsKey(id)).Except(stale).ToArray(),
            requestedIds.Where(id => !found.ContainsKey(id)).ToArray(),
            stale);

        foreach (var author in result.Changed.Select(id => found[id].user_id).Distinct())
            await userComments.InvalidateAuthorCommentsAsync(author);

        logger.LogInformation(
            "Admin {AdminId} performed {Action} on comments {@CommentIds} with reason {ReasonCode} and note {Note}. Changed {@Changed}, skipped {@Skipped}, not found {@NotFound}, stale {@Stale}",
            actorId, action, requestedIds, reasonCode, note,
            result.Changed, result.Skipped, result.NotFound, result.Stale);

        return result;
    }
}
