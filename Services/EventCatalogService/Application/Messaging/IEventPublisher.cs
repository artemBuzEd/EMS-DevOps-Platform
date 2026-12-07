using Domain.Entities;

namespace Application.Messaging;

public interface IEventPublisher
{
    // returns only once the broker has confirmed the message
    Task PublishAsync(OutboxMessage message, CancellationToken cancellationToken);
}
