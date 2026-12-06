namespace DAL.Entities;

public class TrainingSample
{
    public int comment_id { get; set; }
    public required string text { get; set; }
    public TrainingSampleDecision decision { get; set; }
    public string? reason_code { get; set; }
    public string? note { get; set; }
    public LabelSource label_source { get; set; }
    public string? model_label { get; set; }
    public double? hate_probability { get; set; }
    public double? offensive_probability { get; set; }
    public double? neither_probability { get; set; }
    public double? toxicity_score { get; set; }
    public string? model_version { get; set; }
    public DateTime created_at { get; set; }
    public DateTime updated_at { get; set; }
}
