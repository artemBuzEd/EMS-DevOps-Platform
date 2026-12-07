using Domain.Interfaces;
using Microsoft.Extensions.Logging;

namespace Application.Messaging;

public class OutboxDispatcher(IOutboxRepository outbox, IEventPublisher publisher, ILogger<OutboxDispatcher> logger)
{
    private const int BatchSize = 50;
    private const int MaxErrorLength = 500;

    // false means a publish failed and the caller should back off
    public async Task<bool> SendPendingAsync(CancellationToken cancellationToken)
    {
        foreach (var message in await outbox.GetUnsentAsync(BatchSize, cancellationToken))
        {
            try
            {
                await publisher.PublishAsync(message, cancellationToken);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Could not publish message {MessageId}, correlation {CorrelationId}",
                    message.Id, message.CorrelationId);
                var error = ex.Message.Length > MaxErrorLength ? ex.Message[..MaxErrorLength] : ex.Message;
                await outbox.MarkFailedAsync(message.Id, error, cancellationToken);
                return false;
            }

            await outbox.MarkSentAsync(message.Id, DateTime.UtcNow, cancellationToken);
        }

        return true;
    }
}
