using BLL.Moderation;
using RabbitMQ.Client;

namespace WebApplication1.Messaging;

public class ModerationResultsConsumer(IServiceProvider services, ILogger<ModerationResultsConsumer> logger)
    : QueueConsumerService(services, logger)
{
    protected override string Queue => ModerationTopology.ResultQueue;

    protected override void Declare(IModel channel) => ModerationTopology.Declare(channel);

    protected override Task<ResultDisposition> HandleAsync(IServiceProvider scope, ReadOnlyMemory<byte> body,
        CancellationToken cancellationToken) =>
        scope.GetRequiredService<ModerationResultHandler>().HandleAsync(body, cancellationToken);
}
