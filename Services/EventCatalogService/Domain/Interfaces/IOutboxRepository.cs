using Domain.Entities;

namespace Domain.Interfaces;

public interface IOutboxRepository
{
    // joins the transaction of the unit of work when one is open
    Task AddAsync(OutboxMessage message, CancellationToken cancellationToken);
    Task<IReadOnlyList<OutboxMessage>> GetUnsentAsync(int limit, CancellationToken cancellationToken);
    Task MarkSentAsync(string id, DateTime sentAt, CancellationToken cancellationToken);
    Task MarkFailedAsync(string id, string error, CancellationToken cancellationToken);
}
