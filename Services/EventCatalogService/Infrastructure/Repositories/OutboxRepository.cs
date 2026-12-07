using Domain.Entities;
using Domain.Interfaces;
using Infrastructure.Common;
using Infrastructure.DbContext;
using MongoDB.Driver;

namespace Infrastructure.Repositories;

public class OutboxRepository(MongoDbContext context, IMongoUnitOfWork unitOfWork) : IOutboxRepository
{
    public Task AddAsync(OutboxMessage message, CancellationToken cancellationToken) =>
        unitOfWork.Session.IsInTransaction
            ? context.Outbox.InsertOneAsync(unitOfWork.Session, message, cancellationToken: cancellationToken)
            : context.Outbox.InsertOneAsync(message, cancellationToken: cancellationToken);

    public async Task<IReadOnlyList<OutboxMessage>> GetUnsentAsync(int limit, CancellationToken cancellationToken) =>
        await context.Outbox.Find(m => m.SentAt == null)
            .SortBy(m => m.CreatedAt)
            .Limit(limit)
            .ToListAsync(cancellationToken);

    public Task MarkSentAsync(string id, DateTime sentAt, CancellationToken cancellationToken) =>
        context.Outbox.UpdateOneAsync(m => m.Id == id,
            Builders<OutboxMessage>.Update.Set(m => m.SentAt, sentAt),
            cancellationToken: cancellationToken);

    public Task MarkFailedAsync(string id, string error, CancellationToken cancellationToken) =>
        context.Outbox.UpdateOneAsync(m => m.Id == id,
            Builders<OutboxMessage>.Update.Inc(m => m.Attempts, 1).Set(m => m.LastError, error),
            cancellationToken: cancellationToken);
}
