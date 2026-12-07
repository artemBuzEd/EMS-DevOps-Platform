using BLL.Moderation;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace WebApplication1.Messaging;

// one queue with manual acks and a handler that says what to do with each delivery
public abstract class QueueConsumerService(IServiceProvider services, ILogger logger) : BackgroundService
{
    private const ushort PrefetchCount = 16;
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan FirstRequeueDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan MaxRequeueDelay = TimeSpan.FromSeconds(60);
    // automatic recovery gets this many checks to bring a channel back before it is replaced
    private const int ChecksBeforeResubscribing = 3;

    private TimeSpan _requeueDelay = FirstRequeueDelay;

    protected abstract string Queue { get; }

    protected abstract void Declare(IModel channel);

    protected abstract Task<ResultDisposition> HandleAsync(IServiceProvider scope, ReadOnlyMemory<byte> body,
        CancellationToken cancellationToken);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        IModel? channel = null;
        AsyncEventingBasicConsumer? consumer = null;
        var failedChecks = 0;
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    if (channel is null)
                        (channel, consumer) = Subscribe(stoppingToken);
                    else if (channel.IsOpen && consumer!.IsRunning)
                        failedChecks = 0;
                    else if (++failedChecks >= ChecksBeforeResubscribing)
                    {
                        channel.Dispose();
                        channel = null;
                        failedChecks = 0;
                    }
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Could not consume from {Queue}, trying again", Queue);
                    channel = null;
                }

                await Task.Delay(CheckInterval, stoppingToken);
            }
        }
        finally
        {
            channel?.Dispose();
        }
    }

    private (IModel, AsyncEventingBasicConsumer) Subscribe(CancellationToken stoppingToken)
    {
        var channel = services.GetRequiredService<IConnection>().CreateModel();
        try
        {
            Declare(channel);
            channel.BasicQos(prefetchSize: 0, PrefetchCount, global: false);
            var consumer = new AsyncEventingBasicConsumer(channel);
            consumer.Received += (_, delivery) => OnReceivedAsync(channel, delivery, stoppingToken);
            channel.BasicConsume(Queue, autoAck: false, consumer);
            return (channel, consumer);
        }
        catch
        {
            channel.Dispose();
            throw;
        }
    }

    private async Task OnReceivedAsync(IModel channel, BasicDeliverEventArgs delivery,
        CancellationToken stoppingToken)
    {
        try
        {
            ResultDisposition disposition;
            using (var scope = services.CreateScope())
            {
                disposition = await HandleAsync(scope.ServiceProvider, delivery.Body.ToArray(), stoppingToken);
            }

            switch (disposition)
            {
                case ResultDisposition.Ack:
                    _requeueDelay = FirstRequeueDelay;
                    channel.BasicAck(delivery.DeliveryTag, multiple: false);
                    break;
                case ResultDisposition.Reject:
                    channel.BasicReject(delivery.DeliveryTag, requeue: false);
                    break;
                default:
                    // the growing pause rides out an outage without spending a queue delivery limit
                    await Task.Delay(_requeueDelay, stoppingToken);
                    _requeueDelay = TimeSpan.FromTicks(Math.Min(_requeueDelay.Ticks * 2, MaxRequeueDelay.Ticks));
                    channel.BasicNack(delivery.DeliveryTag, multiple: false, requeue: true);
                    break;
            }
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
        {
            // an unacked delivery returns to the queue when the channel is replaced
            logger.LogError(ex, "Could not settle a delivery from {Queue}, replacing the channel", Queue);
            channel.Abort();
        }
        catch (OperationCanceledException)
        {
            // shutting down so the delivery stays unacked and is delivered again
        }
    }
}
