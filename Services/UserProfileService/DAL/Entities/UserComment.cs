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
    
    public virtual UserProfile user { get; set; }
}
