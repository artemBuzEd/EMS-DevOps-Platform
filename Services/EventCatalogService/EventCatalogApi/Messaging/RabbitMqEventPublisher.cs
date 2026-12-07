using System.Text;
using Application.Messaging;
using Common.Messaging;
using Domain.Entities;
using RabbitMQ.Client;

namespace Check.Messaging;

// used by the outbox publisher only since a rabbitmq channel is not thread safe
public sealed class RabbitMqEventPublisher(IServiceProvider services) : IEventPublisher, IDisposable
{
    private static readonly TimeSpan ConfirmTimeout = TimeSpan.FromSeconds(10);

    private IModel? _channel;
    private bool _returned;

    public Task PublishAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var channel = _channel ??= Open();
            var properties = channel.CreateBasicProperties();
            properties.MessageId = message.Id;
            properties.CorrelationId = message.CorrelationId;
            properties.ContentType = "application/json";
            properties.Persistent = true;

            _returned = false;
            channel.BasicPublish(EventsTopology.Exchange, message.RoutingKey, mandatory: true,
                properties, Encoding.UTF8.GetBytes(message.Payload));
            channel.WaitForConfirmsOrDie(ConfirmTimeout);
            // a returned message is still confirmed
            if (_returned)
                throw new InvalidOperationException("The broker could not route the message.");
        }
        catch
        {
            Dispose();
            throw;
        }

        return Task.CompletedTask;
    }

    public void Dispose()
    {
        var channel = _channel;
        _channel = null;
        channel?.Dispose();
    }

    private IModel Open()
    {
        // resolved here so an unreachable broker fails the publish and not the startup
        var channel = services.GetRequiredService<IConnection>().CreateModel();
        EventsTopology.Declare(channel);
        channel.ConfirmSelect();
        channel.BasicReturn += (_, _) => _returned = true;
        return channel;
    }
}
