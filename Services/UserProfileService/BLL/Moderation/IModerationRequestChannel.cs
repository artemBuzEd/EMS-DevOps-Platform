namespace BLL.Moderation;

public interface IModerationRequestChannel
{
    // returns only once the broker has confirmed the message
    Task PublishAsync(Guid messageId, string correlationId, string payload, CancellationToken cancellationToken);
}
