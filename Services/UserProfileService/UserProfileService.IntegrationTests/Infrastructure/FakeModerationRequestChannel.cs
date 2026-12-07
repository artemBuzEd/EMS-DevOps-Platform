using System.Collections.Concurrent;
using System.Text.Json;
using BLL.Moderation;

namespace UserProfileService.IntegrationTests.Infrastructure;

public sealed record SentModerationRequest(Guid MessageId, string CorrelationId, JsonElement Body)
{
    public int CommentId => Body.GetProperty("comment_id").GetInt32();
}

public sealed class FakeModerationRequestChannel : IModerationRequestChannel
{
    private readonly ConcurrentQueue<SentModerationRequest> _sent = new();

    public IReadOnlyList<SentModerationRequest> Sent => _sent.ToArray();

    public Exception? Failure { get; set; }

    public Func<Task>? BeforeConfirm { get; set; }

    public async Task PublishAsync(Guid messageId, string correlationId, string payload,
        CancellationToken cancellationToken)
    {
        if (BeforeConfirm is not null)
            await BeforeConfirm();
        if (Failure is not null)
            throw Failure;

        using var document = JsonDocument.Parse(payload);
        _sent.Enqueue(new SentModerationRequest(messageId, correlationId, document.RootElement.Clone()));
    }
}
