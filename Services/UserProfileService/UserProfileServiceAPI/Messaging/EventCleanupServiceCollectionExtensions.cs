using BLL.Events;

namespace WebApplication1.Messaging;

public static class EventCleanupServiceCollectionExtensions
{
    // the broker connection is the one comment moderation registers
    public static void AddEventCleanup(this WebApplicationBuilder builder)
    {
        builder.Services.AddScoped<EventDeletedHandler>();

        // tests have no broker and call the handler themselves
        if (!builder.Environment.IsEnvironment("Testing"))
            builder.Services.AddHostedService<EventDeletedConsumer>();
    }
}
