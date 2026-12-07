using BLL.Moderation;

namespace WebApplication1.Messaging;

public class OutboxPublisherService(IServiceScopeFactory scopes, ILogger<OutboxPublisherService> logger)
    : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // connecting blocks so it must not happen on the startup thread
        await Task.Yield();
        var delay = PollInterval;
        while (!stoppingToken.IsCancellationRequested)
        {
            var succeeded = false;
            try
            {
                using var scope = scopes.CreateScope();
                succeeded = await scope.ServiceProvider.GetRequiredService<OutboxDispatcher>()
                    .SendPendingAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "The moderation outbox could not be processed");
            }

            delay = succeeded ? PollInterval : TimeSpan.FromTicks(Math.Min(delay.Ticks * 2, MaxBackoff.Ticks));
            await Task.Delay(delay, stoppingToken);
        }
    }
}
