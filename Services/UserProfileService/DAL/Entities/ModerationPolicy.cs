namespace DAL.Entities;

public class ModerationPolicy
{
    public const int SingletonId = 1;

    public int id { get; set; } = SingletonId;
    public ModerationMode mode { get; set; }
    public decimal review_threshold { get; set; }
    public decimal reject_threshold { get; set; }
    public decimal hate_review_threshold { get; set; }
    public bool auto_reject_enabled { get; set; }
    public int version { get; set; }
    public DateTime updated_at { get; set; }
    public string? updated_by { get; set; }
}
