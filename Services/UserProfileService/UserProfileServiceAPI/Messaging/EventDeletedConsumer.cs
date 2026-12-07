using BLL.Events;
using BLL.Moderation;
using Common.Messaging;
using RabbitMQ.Client;

namespace WebApplication1.Messaging;

public class EventDeletedConsumer(IServiceProvider services, ILogger<EventDeletedConsumer> logger)
    : QueueConsumerService(services, logger)
{
    protected override string Queue => EventsTopology.EventDeletedQueue;

    protected override void Declare(IModel channel) => EventsTopology.Declare(channel);

    protected override Task<ResultDisposition> HandleAsync(IServiceProvider scope, ReadOnlyMemory<byte> body,
        CancellationToken cancellationToken) =>
        scope.GetRequiredService<EventDeletedHandler>().HandleAsync(body, cancellationToken);
}
