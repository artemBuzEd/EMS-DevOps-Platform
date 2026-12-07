using System.Text;
using BLL.Moderation;
using RabbitMQ.Client;

namespace WebApplication1.Messaging;

// used by the outbox publisher only since a rabbitmq channel is not thread safe
public sealed class RabbitMqModerationRequestChannel(IServiceProvider services)
    : IModerationRequestChannel, IDisposable
{
    private static readonly TimeSpan ConfirmTimeout = TimeSpan.FromSeconds(10);

    private IModel? _channel;
    private bool _returned;

    public Task PublishAsync(Guid messageId, string correlationId, string payload,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var channel = _channel ??= Open();
            var properties = channel.CreateBasicProperties();
            properties.MessageId = messageId.ToString();
            properties.CorrelationId = correlationId;
            properties.ContentType = "application/json";
            properties.Persistent = true;

            _returned = false;
            channel.BasicPublish(ModerationTopology.Exchange, ModerationTopology.RequestKey, mandatory: true,
                properties, Encoding.UTF8.GetBytes(payload));
            channel.WaitForConfirmsOrDie(ConfirmTimeout);
            // a returned message is still confirmed
            if (_returned)
                throw new InvalidOperationException("The broker could not route the moderation request.");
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
        ModerationTopology.Declare(channel);
        channel.ConfirmSelect();
        channel.BasicReturn += (_, _) => _returned = true;
        return channel;
    }
}
