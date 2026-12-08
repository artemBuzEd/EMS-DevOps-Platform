namespace BLL.Moderation;

public class ModerationOptions
{
    public const string Section = "Moderation";

    public int PendingAlertMinutes { get; set; } = 5;
}
