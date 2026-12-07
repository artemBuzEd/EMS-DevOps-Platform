using DAL.Entities;

namespace BLL.Moderation;

public static class ModerationDecisionRule
{
    private const string HateLabel = "hate";

    // decimal keeps a score that sits exactly on a threshold from drifting below it
    public static decimal ToxicityScore(double neitherProbability) => 1m - (decimal)neitherProbability;

    public static (CommentStatus Status, string? ReasonCode) Decide(ModerationOptions policy,
        decimal toxicityScore, double hateProbability, string label)
    {
        if (policy.AutoRejectEnabled && toxicityScore >= policy.RejectThreshold)
            return (CommentStatus.Rejected,
                label == HateLabel ? RejectReasonCodes.Hate : RejectReasonCodes.Toxic);

        var needsReview = toxicityScore >= policy.ReviewThreshold
                          || toxicityScore >= policy.RejectThreshold
                          || (decimal)hateProbability >= policy.HateReviewThreshold;
        return (needsReview ? CommentStatus.InReview : CommentStatus.Published, null);
    }
}
