namespace DAL.Entities;

public class UserComment
{
    public const int MaxTextLength = 500;

    public int id { get; set; }
    public string user_id { get; set; }
    public string event_id { get; set; }
    public string comment { get; set; }
    public int rating { get; set; }
    public DateTime added_at { get; set; } = DateTime.Now;
    public bool is_changed { get; set; } = false;

    public CommentStatus status { get; set; } = CommentStatus.Published;
    public CommentDecisionSource? decision_source { get; set; }
    public string? decision_actor_id { get; set; }
    public DateTime? decision_at { get; set; }
    public string? decision_reason_code { get; set; }
    public string? decision_note { get; set; }

    public int version { get; set; } = 1;
    public Guid? current_moderation_attempt_id { get; set; }
    // a held comment has no request to time the wait from
    public DateTime? held_at { get; set; }
    public double? toxicity_score { get; set; }
    public double? hate_probability { get; set; }
    public double? offensive_probability { get; set; }
    public double? neither_probability { get; set; }
    public string? model_label { get; set; }
    public string? model_version { get; set; }
    public int? policy_version { get; set; }
    public DateTime? judged_at { get; set; }
    
    public virtual UserProfile user { get; set; }

    public void StartModerationAttempt()
    {
        status = CommentStatus.Pending;
        current_moderation_attempt_id = Guid.NewGuid();
        held_at = null;
    }

    public void EnterModeration(ModerationPolicy policy, DateTime enteredAt)
    {
        switch (policy.mode)
        {
            case ModerationMode.Bypass:
                status = CommentStatus.Published;
                current_moderation_attempt_id = null;
                held_at = null;
                // with no decision source this shows the model was skipped
                policy_version = policy.version;
                break;
            case ModerationMode.Hold:
                status = CommentStatus.Pending;
                current_moderation_attempt_id = null;
                held_at = enteredAt;
                break;
            default:
                StartModerationAttempt();
                break;
        }
    }

    // the model never saw the new text so nothing decided about the old one still holds
    public void ResetForNewText(ModerationPolicy policy, DateTime editedAt)
    {
        version++;
        ClearModelScores();
        decision_source = null;
        decision_actor_id = null;
        decision_at = null;
        decision_reason_code = null;
        decision_note = null;
        EnterModeration(policy, editedAt);
    }

    private void ClearModelScores()
    {
        toxicity_score = null;
        hate_probability = null;
        offensive_probability = null;
        neither_probability = null;
        model_label = null;
        model_version = null;
        policy_version = null;
        judged_at = null;
    }
}
