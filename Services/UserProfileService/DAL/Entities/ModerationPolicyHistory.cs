namespace DAL.Entities;

public class ModerationPolicyHistory
{
    public int version { get; set; }
    public ModerationMode mode { get; set; }
    public decimal review_threshold { get; set; }
    public decimal reject_threshold { get; set; }
    public decimal hate_review_threshold { get; set; }
    public bool auto_reject_enabled { get; set; }
    public DateTime changed_at { get; set; }
    public string? changed_by { get; set; }
    public required string reason { get; set; }

    public static ModerationPolicyHistory Of(ModerationPolicy policy, string reason) => new()
    {
        version = policy.version,
        mode = policy.mode,
        review_threshold = policy.review_threshold,
        reject_threshold = policy.reject_threshold,
        hate_review_threshold = policy.hate_review_threshold,
        auto_reject_enabled = policy.auto_reject_enabled,
        changed_at = policy.updated_at,
        changed_by = policy.updated_by,
        reason = reason
    };
}
