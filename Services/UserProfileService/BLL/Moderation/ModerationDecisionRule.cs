using DAL.Entities;

namespace BLL.Moderation;

public static class ModerationDecisionRule
{
    private const string HateLabel = "hate";
    private const string OffensiveLabel = "offensive";

    // decimal keeps a score that sits exactly on a threshold from drifting below it
    public static decimal ToxicityScore(double neitherProbability) => 1m - (decimal)neitherProbability;

    public static (CommentStatus Status, string? ReasonCode) Decide(ModerationOptions policy,
        decimal toxicityScore, double hateProbability, string label)
    {
        if (policy.AutoRejectEnabled && toxicityScore >= policy.RejectThreshold)
            return (CommentStatus.Rejected, ReasonCodeFor(label));

        var needsReview = toxicityScore >= policy.ReviewThreshold
                          || toxicityScore >= policy.RejectThreshold
                          || (decimal)hateProbability >= policy.HateReviewThreshold;
        return (needsReview ? CommentStatus.InReview : CommentStatus.Published, null);
    }

    // neither is never kept because the model is confidently wrong about non english text
    public static bool IsPseudoLabel(decimal threshold, decimal toxicityScore, string label) =>
        label is HateLabel or OffensiveLabel && toxicityScore >= threshold;

    public static string ReasonCodeFor(string harmfulLabel) =>
        harmfulLabel == HateLabel ? RejectReasonCodes.Hate : RejectReasonCodes.Toxic;
}
