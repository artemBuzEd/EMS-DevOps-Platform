using RabbitMQ.Client;

namespace WebApplication1.Messaging;

// must match app/consumer.py in the detox service or the broker refuses the declaration
public static class ModerationTopology
{
    public const string Exchange = "moderation";
    public const string RequestQueue = "moderation.requests";
    public const string RequestKey = "request";
    public const string DeadLetterQueue = "moderation.requests.dlq";
    public const string ResultQueue = "moderation.results";
    public const string ResultKey = "result";
    public const int DeliveryLimit = 5;

    public static void Declare(IModel channel)
    {
        channel.ExchangeDeclare(Exchange, ExchangeType.Direct, durable: true);
        DeclareQueue(channel, DeadLetterQueue);
        DeclareQueue(channel, ResultQueue);
        channel.QueueBind(ResultQueue, Exchange, ResultKey);
        DeclareQueue(channel, RequestQueue, new Dictionary<string, object>
        {
            ["x-delivery-limit"] = DeliveryLimit,
            ["x-dead-letter-exchange"] = "",
            ["x-dead-letter-routing-key"] = DeadLetterQueue
        });
        channel.QueueBind(RequestQueue, Exchange, RequestKey);
    }

    private static void DeclareQueue(IModel channel, string name, Dictionary<string, object>? arguments = null)
    {
        arguments ??= new Dictionary<string, object>();
        arguments["x-queue-type"] = "quorum";
        channel.QueueDeclare(name, durable: true, exclusive: false, autoDelete: false, arguments);
    }
}
