using Domain.Entities;
using Domain.Interfaces;

namespace EventCatalogApi.IntegrationTests.Infrastructure;

public class InMemoryOutboxRepository(List<string> journal) : IOutboxRepository
{
    private readonly List<OutboxMessage> _messages = [];

    public IReadOnlyList<OutboxMessage> Messages => _messages.ToList();

    public bool FailWrites { get; set; }

    public Task AddAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        if (FailWrites)
            throw new InvalidOperationException("The outbox is unavailable.");

        _messages.Add(message);
        journal.Add("message added");
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<OutboxMessage>> GetUnsentAsync(int limit, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<OutboxMessage>>(
            _messages.Where(m => m.SentAt is null).OrderBy(m => m.CreatedAt).Take(limit).ToList());

    public Task MarkSentAsync(string id, DateTime sentAt, CancellationToken cancellationToken)
    {
        _messages.Single(m => m.Id == id).SentAt = sentAt;
        journal.Add("marked sent");
        return Task.CompletedTask;
    }

    public Task MarkFailedAsync(string id, string error, CancellationToken cancellationToken)
    {
        var message = _messages.Single(m => m.Id == id);
        message.Attempts++;
        message.LastError = error;
        return Task.CompletedTask;
    }

    public Action Snapshot()
    {
        var before = _messages.ToList();
        return () =>
        {
            _messages.Clear();
            _messages.AddRange(before);
        };
    }
}
