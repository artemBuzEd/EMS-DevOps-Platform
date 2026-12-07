using Application.Messaging;
using Domain.Entities;

namespace EventCatalogApi.IntegrationTests.Infrastructure;

public class FakeEventPublisher(List<string> journal) : IEventPublisher
{
    public List<OutboxMessage> Confirmed { get; } = [];

    // stands for a broker that never confirms
    public bool Unreachable { get; set; }

    public Task PublishAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        if (Unreachable)
            throw new IOException("The broker did not confirm the message.");

        Confirmed.Add(message);
        journal.Add("confirmed");
        return Task.CompletedTask;
    }
}
