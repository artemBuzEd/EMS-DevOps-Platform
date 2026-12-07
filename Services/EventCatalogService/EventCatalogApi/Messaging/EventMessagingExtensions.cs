using Application.Messaging;

namespace Check.Messaging;

public static class EventMessagingExtensions
{
    public static void AddEventMessaging(this WebApplicationBuilder builder)
    {
        builder.Services.AddScoped<OutboxDispatcher>();

        // tests have no broker and register their own publisher
        if (builder.Environment.IsEnvironment("Testing"))
            return;

        builder.AddRabbitMQClient("rabbitmq");
        builder.Services.AddSingleton<IEventPublisher, RabbitMqEventPublisher>();
        builder.Services.AddHostedService<OutboxPublisherService>();
    }
}
