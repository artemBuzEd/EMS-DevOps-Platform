using DAL.Entities;

namespace BLL.Moderation;

public static class ModerationDecisionRule
{
    private const string HateLabel = "hate";
    private const string OffensiveLabel = "offensive";

    // decimal keeps a score that sits exactly on a threshold from drifting below it
    public static decimal ToxicityScore(double neitherProbability) => 1m - (decimal)neitherProbability;

    public static (CommentStatus Status, string? ReasonCode) Decide(ModerationPolicy policy,
        decimal toxicityScore, double hateProbability, string label)
    {
        if (policy.auto_reject_enabled && toxicityScore >= policy.reject_threshold)
            return (CommentStatus.Rejected, ReasonCodeFor(label));

        var needsReview = toxicityScore >= policy.review_threshold
                          || toxicityScore >= policy.reject_threshold
                          || (decimal)hateProbability >= policy.hate_review_threshold;
        return (needsReview ? CommentStatus.InReview : CommentStatus.Published, null);
    }

    // neither is never kept because the model is confidently wrong about non english text
    public static bool IsPseudoLabel(decimal threshold, decimal toxicityScore, string label) =>
        label is HateLabel or OffensiveLabel && toxicityScore >= threshold;

    public static string ReasonCodeFor(string harmfulLabel) =>
        harmfulLabel == HateLabel ? RejectReasonCodes.Hate : RejectReasonCodes.Toxic;
}
