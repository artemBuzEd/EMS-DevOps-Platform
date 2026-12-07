using RabbitMQ.Client;

namespace Common.Messaging;

public static class EventsTopology
{
    public const string Exchange = "events";
    public const string EventDeletedKey = "event.deleted";
    public const string EventDeletedQueue = "userprofile.event-deleted";

    // publisher and consumer both declare everything so nothing sent before the consumer starts is dropped
    public static void Declare(IModel channel)
    {
        channel.ExchangeDeclare(Exchange, ExchangeType.Topic, durable: true);
        channel.QueueDeclare(EventDeletedQueue, durable: true, exclusive: false, autoDelete: false,
            new Dictionary<string, object>
            {
                ["x-queue-type"] = "quorum",
                // the default limit drops a message after twenty redeliveries and nothing would redo the cleanup
                ["x-delivery-limit"] = -1
            });
        channel.QueueBind(EventDeletedQueue, Exchange, EventDeletedKey);
    }
}
