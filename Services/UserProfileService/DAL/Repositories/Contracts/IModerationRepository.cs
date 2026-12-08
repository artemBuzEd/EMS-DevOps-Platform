using DAL.Entities;
using DAL.Entities.HelpModels;
using DAL.Helpers;

namespace DAL.Repositories.Contracts;

public interface IModerationRepository
{
    void AddRequest(ModerationOutboxMessage request);
    Task<List<ModerationOutboxMessage>> GetUnsentRequestsAsync(int count, CancellationToken cancellationToken);
    Task MarkRequestSentAsync(int id, DateTime sentAt, CancellationToken cancellationToken);
    Task MarkRequestFailedAsync(int id, string error, CancellationToken cancellationToken);
    Task<bool> HasResultAsync(Guid messageId, CancellationToken cancellationToken);
    void AddResult(ModerationResult result);
    Task<ModerationPolicy> GetPolicyAsync(CancellationToken cancellationToken);
    Task<bool> ReplacePolicyAsync(ModerationPolicy policy, int expectedVersion, CancellationToken cancellationToken);
    void AddPolicyChange(ModerationPolicyHistory change);
    Task<PagedList<ModerationPolicyHistory>> GetPolicyHistoryAsync(ModerationPolicyHistoryParameters parameters,
        CancellationToken cancellationToken);
}
