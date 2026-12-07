using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Json;

namespace Common.Messaging;

public sealed record EventDeleted(Guid MessageId, string EventId, DateTime DeletedAt, string CorrelationId)
{
    public const int SchemaVersion = 1;

    // amqp short strings hold at most this many bytes
    private const int MaxCorrelationIdBytes = 255;
    private const int EventIdLength = 24;

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    public static EventDeleted For(string eventId, DateTime deletedAt, string? correlationId) =>
        new(Guid.NewGuid(), eventId, deletedAt,
            string.IsNullOrEmpty(correlationId)
            || Encoding.UTF8.GetByteCount(correlationId) > MaxCorrelationIdBytes
                ? Guid.NewGuid().ToString()
                : correlationId);

    public string ToJson() => JsonSerializer.Serialize(
        new Wire(SchemaVersion, MessageId, EventId, DeletedAt, CorrelationId), Options);

    // the problem never quotes the body
    public static bool TryParse(ReadOnlySpan<byte> body,
        [NotNullWhen(true)] out EventDeleted? message, [NotNullWhen(false)] out string? problem)
    {
        message = null;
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
                Schema: SchemaVersion, MessageId: { } messageId, EventId: { Length: EventIdLength } eventId,
                DeletedAt: { } deletedAt
            }
            || !eventId.All(char.IsAsciiHexDigit))
        {
            problem = "missing fields, unknown schema or malformed event id";
            return false;
        }

        message = new EventDeleted(messageId, eventId, deletedAt, wire.CorrelationId ?? string.Empty);
        problem = null;
        return true;
    }

    private sealed record Wire(
        int? Schema,
        Guid? MessageId,
        string? EventId,
        DateTime? DeletedAt,
        string? CorrelationId);
}
