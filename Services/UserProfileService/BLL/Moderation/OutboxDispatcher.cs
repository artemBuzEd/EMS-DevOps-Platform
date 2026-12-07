using DAL.UoW;
using Microsoft.Extensions.Logging;

namespace BLL.Moderation;

public class OutboxDispatcher(
    IUnitOfWork unitOfWork,
    IModerationRequestChannel channel,
    ILogger<OutboxDispatcher> logger)
{
    private const int BatchSize = 50;
    private const int MaxErrorLength = 500;

    // false means a publish failed and the caller should back off
    public async Task<bool> SendPendingAsync(CancellationToken cancellationToken)
    {
        var repository = unitOfWork.ModerationRepository;
        foreach (var request in await repository.GetUnsentRequestsAsync(BatchSize, cancellationToken))
        {
            try
            {
                await channel.PublishAsync(request.message_id, request.correlation_id, request.payload,
                    cancellationToken);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning(ex,
                    "Could not publish the moderation request for comment {CommentId}, attempt {AttemptId}",
                    request.comment_id, request.moderation_attempt_id);
                var error = ex.Message.Length > MaxErrorLength ? ex.Message[..MaxErrorLength] : ex.Message;
                await repository.MarkRequestFailedAsync(request.id, error, cancellationToken);
                return false;
            }

            await repository.MarkRequestSentAsync(request.id, DateTime.UtcNow, cancellationToken);
        }

        return true;
    }
}
