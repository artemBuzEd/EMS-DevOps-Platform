namespace BLL.DTOs.Responce;

public sealed record ModerationPolicyResponse(
    string Mode,
    decimal ReviewThreshold,
    decimal RejectThreshold,
    decimal HateReviewThreshold,
    bool AutoRejectEnabled,
    int Version,
    DateTime UpdatedAt,
    string? UpdatedBy);

public sealed record ModerationPolicyChangeResponse(
    int Version,
    string Mode,
    decimal ReviewThreshold,
    decimal RejectThreshold,
    decimal HateReviewThreshold,
    bool AutoRejectEnabled,
    DateTime ChangedAt,
    string? ChangedBy,
    string Reason);

public sealed record ModerationPolicyUpdateResult(bool Saved, ModerationPolicyResponse Policy);
