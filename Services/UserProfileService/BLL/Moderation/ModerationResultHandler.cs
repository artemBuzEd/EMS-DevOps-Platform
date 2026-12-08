using BLL.Services.Contracts;
using DAL.DTO;
using DAL.Entities;
using DAL.UoW;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BLL.Moderation;

public enum ResultDisposition
{
    Ack,
    Reject,
    Requeue
}

public class ModerationResultHandler(
    IUnitOfWork unitOfWork,
    IUserCommentService userComments,
    IOptions<TrainingSampleOptions> trainingSampleOptions,
    ILogger<ModerationResultHandler> logger)
{
    public async Task<ResultDisposition> HandleAsync(ReadOnlyMemory<byte> body, CancellationToken cancellationToken)
    {
        if (!ModerationResultMessage.TryParse(body.Span, out var result, out var problem))
        {
            logger.LogWarning("Rejecting an unreadable moderation result of {Length} bytes: {Problem}",
                body.Length, problem);
            return ResultDisposition.Reject;
        }

        try
        {
            var changedAuthorId = await RecordAsync(result, cancellationToken);
            if (changedAuthorId is not null)
                await userComments.InvalidateAuthorCommentsAsync(changedAuthorId);
            return ResultDisposition.Ack;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(ex,
                "Could not record the moderation result for comment {CommentId}, attempt {AttemptId}, correlation {CorrelationId}",
                result.CommentId, result.ModerationAttemptId, result.CorrelationId);
            return ResultDisposition.Requeue;
        }
    }

    // returns the author when the result changed their comment
    private async Task<string?> RecordAsync(ModerationResultMessage result, CancellationToken cancellationToken)
    {
        var moderation = unitOfWork.ModerationRepository;
        await unitOfWork.BeginTransactionAsync(cancellationToken);
        try
        {
            if (await moderation.HasResultAsync(result.MessageId, cancellationToken))
            {
                await unitOfWork.RollbackTransactionAsync(cancellationToken);
                return null;
            }

            var record = ToRecord(result);
            string? changedAuthorId = null;
            if (result.Scores is not { } scores)
            {
                record.ignore_reason = ResultIgnoreReason.Failed;
            }
            else
            {
                var policy = await moderation.GetPolicyAsync(cancellationToken);
                if (await unitOfWork.UserCommentRepository.ApplyModelJudgementAsync(result.CommentId,
                        result.ModerationAttemptId, result.CommentVersion, Judge(policy, result, scores),
                        cancellationToken))
                {
                    record.applied = true;
                    // read after the update locked the row so this is the text that was scored
                    var comment = (await FindCommentAsync(result.CommentId))!;
                    changedAuthorId = comment.user_id;
                    await KeepPseudoLabelAsync(comment, scores, cancellationToken);
                }
                else
                {
                    record.ignore_reason = WhyIgnored(await FindCommentAsync(result.CommentId), result);
                }
            }

            moderation.AddResult(record);
            await unitOfWork.CompleteAsync(cancellationToken);
            await unitOfWork.CommitTransactionAsync(cancellationToken);

            logger.LogInformation(
                "Moderation result for comment {CommentId}, attempt {AttemptId}, correlation {CorrelationId}: applied {Applied}, ignored because {IgnoreReason}",
                result.CommentId, result.ModerationAttemptId, result.CorrelationId, record.applied,
                record.ignore_reason);
            return changedAuthorId;
        }
        catch
        {
            await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }
    }

    private async Task KeepPseudoLabelAsync(UserComment comment, ModelScores scores,
        CancellationToken cancellationToken)
    {
        var toxicityScore = ModerationDecisionRule.ToxicityScore(scores.Probabilities.Neither);
        if (!ModerationDecisionRule.IsPseudoLabel(trainingSampleOptions.Value.PseudoLabelThreshold, toxicityScore,
                scores.Label))
            return;

        await unitOfWork.TrainingSampleRepository.UpsertModelSampleAsync(comment,
            ModerationDecisionRule.ReasonCodeFor(scores.Label), DateTime.UtcNow, cancellationToken);
    }

    private async Task<UserComment?> FindCommentAsync(int id) =>
        (await unitOfWork.UserCommentRepository.FindByCondition(c => c.id == id)).SingleOrDefault();

    private static ResultIgnoreReason WhyIgnored(UserComment? comment, ModerationResultMessage result)
    {
        if (comment is null)
            return ResultIgnoreReason.CommentMissing;
        if (comment.current_moderation_attempt_id != result.ModerationAttemptId)
            return ResultIgnoreReason.StaleAttempt;
        return comment.version != result.CommentVersion
            ? ResultIgnoreReason.OldVersion
            : ResultIgnoreReason.NotPending;
    }

    private static ModelJudgement Judge(ModerationPolicy policy, ModerationResultMessage result, ModelScores scores)
    {
        var (hate, offensive, neither) = scores.Probabilities;
        var toxicityScore = ModerationDecisionRule.ToxicityScore(neither);
        var (status, reasonCode) = ModerationDecisionRule.Decide(policy, toxicityScore, hate, scores.Label);

        return new ModelJudgement(status, reasonCode, (double)toxicityScore, hate, offensive, neither,
            scores.Label, result.ModelVersion, policy.version, DateTime.UtcNow);
    }

    private static ModerationResult ToRecord(ModerationResultMessage result) => new()
    {
        message_id = result.MessageId,
        moderation_attempt_id = result.ModerationAttemptId,
        comment_id = result.CommentId,
        comment_version = result.CommentVersion,
        outcome = result.Outcome,
        toxicity_score = result.Scores is { } scores
            ? (double)ModerationDecisionRule.ToxicityScore(scores.Probabilities.Neither)
            : null,
        hate_probability = result.Scores?.Probabilities.Hate,
        offensive_probability = result.Scores?.Probabilities.Offensive,
        neither_probability = result.Scores?.Probabilities.Neither,
        label = result.Scores?.Label,
        model_version = result.ModelVersion,
        scored_at = result.ScoredAt,
        processing_ms = result.ProcessingMs,
        error = result.Error,
        received_at = DateTime.UtcNow
    };
}
