using BLL.Moderation;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace WebApplication1.Messaging;

public class ModerationResultsConsumer(
    IServiceProvider services,
    ILogger<ModerationResultsConsumer> logger) : BackgroundService
{
    private const ushort PrefetchCount = 16;
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan RequeueDelay = TimeSpan.FromSeconds(2);
    // automatic recovery gets this many checks to bring a channel back before it is replaced
    private const int ChecksBeforeResubscribing = 3;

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
                    logger.LogWarning(ex, "Could not consume moderation results, trying again");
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
            ModerationTopology.Declare(channel);
            channel.BasicQos(prefetchSize: 0, PrefetchCount, global: false);
            var consumer = new AsyncEventingBasicConsumer(channel);
            consumer.Received += (_, delivery) => OnReceivedAsync(channel, delivery, stoppingToken);
            channel.BasicConsume(ModerationTopology.ResultQueue, autoAck: false, consumer);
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
                disposition = await scope.ServiceProvider.GetRequiredService<ModerationResultHandler>()
                    .HandleAsync(delivery.Body.ToArray(), stoppingToken);
            }

            switch (disposition)
            {
                case ResultDisposition.Ack:
                    channel.BasicAck(delivery.DeliveryTag, multiple: false);
                    break;
                case ResultDisposition.Reject:
                    channel.BasicReject(delivery.DeliveryTag, requeue: false);
                    break;
                default:
                    // a pause so an unavailable database is not hammered
                    await Task.Delay(RequeueDelay, stoppingToken);
                    channel.BasicNack(delivery.DeliveryTag, multiple: false, requeue: true);
                    break;
            }
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
        {
            // an unacked delivery returns to the queue when the channel is replaced
            logger.LogError(ex, "Could not settle a moderation result, replacing the channel");
            channel.Abort();
        }
        catch (OperationCanceledException)
        {
            // shutting down so the delivery stays unacked and is delivered again
        }
    }
}
