using DAL.Entities;

namespace DAL.Repositories.Contracts;

public interface IModerationRepository
{
    void AddRequest(ModerationOutboxMessage request);
    Task<List<ModerationOutboxMessage>> GetUnsentRequestsAsync(int count, CancellationToken cancellationToken);
    Task MarkRequestSentAsync(int id, DateTime sentAt, CancellationToken cancellationToken);
    Task MarkRequestFailedAsync(int id, string error, CancellationToken cancellationToken);
    Task<bool> HasResultAsync(Guid messageId, CancellationToken cancellationToken);
    void AddResult(ModerationResult result);
}
