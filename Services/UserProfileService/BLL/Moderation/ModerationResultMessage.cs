using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using DAL.Entities;

namespace BLL.Moderation;

public sealed record ModelProbabilities(double Hate, double Offensive, double Neither);

public sealed record ModelScores(ModelProbabilities Probabilities, string Label);

public sealed record ModerationResultMessage(
    Guid MessageId,
    Guid ModerationAttemptId,
    int CommentId,
    int CommentVersion,
    ModelScores? Scores,
    string ModelVersion,
    DateTime ScoredAt,
    int ProcessingMs,
    string? Error,
    string? CorrelationId)
{
    private const int MaxErrorLength = 500;

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    public ModerationOutcome Outcome => Scores is null ? ModerationOutcome.Failed : ModerationOutcome.Scored;

    // the problem never quotes the body because it may carry comment text
    public static bool TryParse(ReadOnlySpan<byte> body,
        [NotNullWhen(true)] out ModerationResultMessage? result, [NotNullWhen(false)] out string? problem)
    {
        result = null;
        Wire? wire;
        try
        {
            wire = JsonSerializer.Deserialize<Wire>(body, Options);
        }
        catch (JsonException ex)
        {
            problem = $"invalid json at line {ex.LineNumber} position {ex.BytePositionInLine}";
            return false;
        }

        if (wire is not
            {
                Schema: 1, MessageId: { } messageId, ModerationAttemptId: { } attemptId, CommentId: { } commentId,
                CommentVersion: { } version, ModelVersion: { } modelVersion, ScoredAt: { } scoredAt,
                ProcessingMs: { } processingMs, Outcome: "scored" or "failed"
            })
        {
            problem = "missing fields, unknown schema or unknown outcome";
            return false;
        }

        ModelScores? scores = null;
        if (wire.Outcome == "scored")
        {
            if (wire.Probabilities is not { Hate: { } hate, Offensive: { } offensive, Neither: { } neither }
                || !IsProbability(hate) || !IsProbability(offensive) || !IsProbability(neither)
                || string.IsNullOrEmpty(wire.Label))
            {
                problem = "scored result without usable scores";
                return false;
            }

            scores = new ModelScores(new ModelProbabilities(hate, offensive, neither), wire.Label);
        }

        // postgres cannot store a null character
        var error = wire.Error?.Replace("\0", "");
        if (error?.Length > MaxErrorLength)
            error = error[..MaxErrorLength];

        result = new ModerationResultMessage(messageId, attemptId, commentId, version, scores, modelVersion,
            scoredAt.UtcDateTime, processingMs, error, wire.CorrelationId);
        problem = null;
        return true;
    }

    private static bool IsProbability(double value) => value is >= 0 and <= 1;

    private sealed record Wire(
        int? Schema,
        Guid? MessageId,
        Guid? ModerationAttemptId,
        int? CommentId,
        int? CommentVersion,
        string? Outcome,
        WireProbabilities? Probabilities,
        string? Label,
        string? ModelVersion,
        DateTimeOffset? ScoredAt,
        int? ProcessingMs,
        string? Error,
        string? CorrelationId);

    private sealed record WireProbabilities(double? Hate, double? Offensive, double? Neither);
}
