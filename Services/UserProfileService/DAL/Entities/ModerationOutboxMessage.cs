namespace DAL.Entities;

public class ModerationOutboxMessage
{
    public int id { get; set; }
    public Guid message_id { get; set; }
    public Guid moderation_attempt_id { get; set; }
    public int comment_id { get; set; }
    public int comment_version { get; set; }
    public required string payload { get; set; }
    public required string correlation_id { get; set; }
    public DateTime created_at { get; set; }
    public DateTime? sent_at { get; set; }
    public int attempt_count { get; set; }
    public string? last_error { get; set; }
}
