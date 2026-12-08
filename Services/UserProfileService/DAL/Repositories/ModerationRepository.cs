using DAL.Entities;
using DAL.Entities.HelpModels;
using DAL.EntityConfig;
using DAL.Helpers;
using DAL.Repositories.Contracts;
using Microsoft.EntityFrameworkCore;

namespace DAL.Repositories;

public class ModerationRepository(UserProfileDbContext dbContext) : IModerationRepository
{
    public void AddRequest(ModerationOutboxMessage request) => dbContext.ModerationOutbox.Add(request);

    // rows that keep failing sort last so they cannot block the others
    public Task<List<ModerationOutboxMessage>> GetUnsentRequestsAsync(int count, CancellationToken cancellationToken) =>
        dbContext.ModerationOutbox.AsNoTracking()
            .Where(request => request.sent_at == null)
            .OrderBy(request => request.attempt_count).ThenBy(request => request.id)
            .Take(count)
            .ToListAsync(cancellationToken);

    public Task MarkRequestSentAsync(int id, DateTime sentAt, CancellationToken cancellationToken) =>
        dbContext.ModerationOutbox.Where(request => request.id == id)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(request => request.sent_at, sentAt)
                .SetProperty(request => request.attempt_count, request => request.attempt_count + 1)
                .SetProperty(request => request.last_error, (string?)null), cancellationToken);

    public Task MarkRequestFailedAsync(int id, string error, CancellationToken cancellationToken) =>
        dbContext.ModerationOutbox.Where(request => request.id == id && request.sent_at == null)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(request => request.attempt_count, request => request.attempt_count + 1)
                .SetProperty(request => request.last_error, error), cancellationToken);

    public Task<bool> HasResultAsync(Guid messageId, CancellationToken cancellationToken) =>
        dbContext.ModerationResults.AnyAsync(result => result.message_id == messageId, cancellationToken);

    public void AddResult(ModerationResult result) => dbContext.ModerationResults.Add(result);

    // never tracked or cached so every instance sees a change at once
    public Task<ModerationPolicy> GetPolicyAsync(CancellationToken cancellationToken) =>
        dbContext.ModerationPolicies.AsNoTracking()
            .SingleAsync(policy => policy.id == ModerationPolicy.SingletonId, cancellationToken);

    public async Task<bool> ReplacePolicyAsync(ModerationPolicy policy, int expectedVersion,
        CancellationToken cancellationToken)
    {
        var updated = await dbContext.ModerationPolicies
            .Where(current => current.id == ModerationPolicy.SingletonId && current.version == expectedVersion)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(current => current.mode, policy.mode)
                .SetProperty(current => current.review_threshold, policy.review_threshold)
                .SetProperty(current => current.reject_threshold, policy.reject_threshold)
                .SetProperty(current => current.hate_review_threshold, policy.hate_review_threshold)
                .SetProperty(current => current.auto_reject_enabled, policy.auto_reject_enabled)
                .SetProperty(current => current.version, policy.version)
                .SetProperty(current => current.updated_at, policy.updated_at)
                .SetProperty(current => current.updated_by, policy.updated_by), cancellationToken);
        return updated == 1;
    }

    public void AddPolicyChange(ModerationPolicyHistory change) => dbContext.ModerationPolicyHistory.Add(change);

    public Task<PagedList<ModerationPolicyHistory>> GetPolicyHistoryAsync(
        ModerationPolicyHistoryParameters parameters, CancellationToken cancellationToken) =>
        PagedList<ModerationPolicyHistory>.ToPagedListAsync(
            dbContext.ModerationPolicyHistory.AsNoTracking().OrderByDescending(change => change.version),
            parameters.Page, parameters.PageSize, cancellationToken);
}
