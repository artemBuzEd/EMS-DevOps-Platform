namespace BLL;

public static class RejectReasonCodes
{
    public const string Spam = "spam";
    public const string Toxic = "toxic";
    public const string Harassment = "harassment";
    public const string Hate = "hate";
    public const string OffTopic = "off-topic";
    public const string Other = "other";

    public static IReadOnlyList<string> All { get; } =
        Array.AsReadOnly(new[] { Spam, Toxic, Harassment, Hate, OffTopic, Other });
}
