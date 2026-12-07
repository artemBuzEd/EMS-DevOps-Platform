using BLL.Moderation;

namespace WebApplication1.Messaging;

public static class ModerationServiceCollectionExtensions
{
    public static void AddCommentModeration(this WebApplicationBuilder builder)
    {
        builder.Services.Configure<ModerationOptions>(builder.Configuration.GetSection(ModerationOptions.Section));
        builder.Services.AddOptions<TrainingSampleOptions>()
            .Bind(builder.Configuration.GetSection(TrainingSampleOptions.Section))
            .Validate(options => options.PseudoLabelThreshold is > 0 and <= 1,
                "TrainingSamples:PseudoLabelThreshold must be above 0 and at most 1")
            .ValidateOnStart();
        builder.Services.AddScoped<OutboxDispatcher>();
        builder.Services.AddScoped<ModerationResultHandler>();

        // tests have no broker and register their own channel
        if (builder.Environment.IsEnvironment("Testing"))
            return;

        builder.AddRabbitMQClient("rabbitmq",
            configureConnectionFactory: factory => factory.DispatchConsumersAsync = true);
        builder.Services.AddSingleton<IModerationRequestChannel, RabbitMqModerationRequestChannel>();
        builder.Services.AddHostedService<OutboxPublisherService>();
        builder.Services.AddHostedService<ModerationResultsConsumer>();
    }
}
