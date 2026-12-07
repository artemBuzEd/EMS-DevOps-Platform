namespace BLL.Moderation;

public class ModerationOptions
{
    public const string Section = "Moderation";
    public const int PolicyVersion = 0;

    public decimal ReviewThreshold { get; set; } = 0.80m;
    public decimal RejectThreshold { get; set; } = 0.90m;
    public decimal HateReviewThreshold { get; set; } = 0.30m;
    public bool AutoRejectEnabled { get; set; }
    public int PendingAlertMinutes { get; set; } = 5;
}
