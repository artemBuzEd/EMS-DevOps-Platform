using Domain.Interfaces;

namespace EventCatalogApi.IntegrationTests.Infrastructure;

// an abort puts both stores back as they were when the transaction began
public class FakeUnitOfWork(InMemoryEventRepository events, InMemoryOutboxRepository outbox, List<string> journal)
    : IUnitOfWork
{
    private Action? _undo;

    public Task BeginTransactionAsync(CancellationToken cancellationToken = default)
    {
        _undo = events.Snapshot() + outbox.Snapshot();
        journal.Add("begin");
        return Task.CompletedTask;
    }

    public Task CommitTransactionAsync(CancellationToken cancellationToken = default)
    {
        _undo = null;
        journal.Add("commit");
        return Task.CompletedTask;
    }

    public Task AbortTransactionAsync(CancellationToken cancellationToken = default)
    {
        _undo?.Invoke();
        _undo = null;
        journal.Add("abort");
        return Task.CompletedTask;
    }

    public void Dispose()
    {
    }
}
