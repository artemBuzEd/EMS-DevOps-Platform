using DAL.Entities;
using DAL.EntityConfig;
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
}
