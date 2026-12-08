namespace BLL.DTOs.Request.ModerationPolicy;

// nullable so a field left out is refused instead of saved as zero or off
public sealed record UpdateModerationPolicyRequest(
    string? Mode,
    decimal? ReviewThreshold,
    decimal? RejectThreshold,
    decimal? HateReviewThreshold,
    bool? AutoRejectEnabled,
    int? Version,
    string? Reason);
