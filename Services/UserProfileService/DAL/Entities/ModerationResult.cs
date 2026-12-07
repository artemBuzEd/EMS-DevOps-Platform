namespace DAL.Entities;

public class ModerationResult
{
    public int id { get; set; }
    public Guid message_id { get; set; }
    public Guid moderation_attempt_id { get; set; }
    public int comment_id { get; set; }
    public int comment_version { get; set; }
    public ModerationOutcome outcome { get; set; }
    public double? toxicity_score { get; set; }
    public double? hate_probability { get; set; }
    public double? offensive_probability { get; set; }
    public double? neither_probability { get; set; }
    public string? label { get; set; }
    public required string model_version { get; set; }
    public DateTime scored_at { get; set; }
    public int processing_ms { get; set; }
    public string? error { get; set; }
    public DateTime received_at { get; set; }
    public bool applied { get; set; }
    public ResultIgnoreReason? ignore_reason { get; set; }
}
