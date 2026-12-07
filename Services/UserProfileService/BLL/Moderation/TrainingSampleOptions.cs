namespace BLL.Moderation;

public class TrainingSampleOptions
{
    public const string Section = "TrainingSamples";

    public decimal PseudoLabelThreshold { get; set; } = 0.95m;
}
