using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DAL.Entities;

namespace BLL.Moderation;

public static class ModerationRequests
{
    // amqp short strings hold at most this many bytes
    private const int MaxCorrelationIdBytes = 255;

    public static ModerationOutboxMessage For(UserComment comment, string? correlationId, DateTime requestedAt)
    {
        var message = new Message(
            Schema: 1,
            MessageId: Guid.NewGuid(),
            ModerationAttemptId: comment.current_moderation_attempt_id!.Value,
            CommentId: comment.id,
            CommentVersion: comment.version,
            Text: comment.comment,
            // the detox service reads at most six fraction digits
            RequestedAt: requestedAt.ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'", CultureInfo.InvariantCulture),
            CorrelationId: string.IsNullOrEmpty(correlationId)
                           || Encoding.UTF8.GetByteCount(correlationId) > MaxCorrelationIdBytes
                ? Guid.NewGuid().ToString()
                : correlationId);

        return new ModerationOutboxMessage
        {
            message_id = message.MessageId,
            moderation_attempt_id = message.ModerationAttemptId,
            comment_id = message.CommentId,
            comment_version = message.CommentVersion,
            correlation_id = message.CorrelationId,
            payload = JsonSerializer.Serialize(message),
            created_at = requestedAt
        };
    }

    private sealed record Message(
        [property: JsonPropertyName("schema")] int Schema,
        [property: JsonPropertyName("message_id")] Guid MessageId,
        [property: JsonPropertyName("moderation_attempt_id")] Guid ModerationAttemptId,
        [property: JsonPropertyName("comment_id")] int CommentId,
        [property: JsonPropertyName("comment_version")] int CommentVersion,
        [property: JsonPropertyName("text")] string Text,
        [property: JsonPropertyName("requested_at")] string RequestedAt,
        [property: JsonPropertyName("correlation_id")] string CorrelationId);
}
