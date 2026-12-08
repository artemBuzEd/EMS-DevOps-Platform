using DAL.DTO;
using DAL.Entities;
using DAL.Entities.HelpModels;
using DAL.EntityConfig;
using DAL.Helpers;
using DAL.Repositories.Contracts;
using Microsoft.EntityFrameworkCore;

namespace DAL.Repositories;

public class UserCommentRepository : GenericRepository<UserComment>, IUserCommentRepository 
{
    public UserCommentRepository(UserProfileDbContext dbContext) : base(dbContext)
    {
        
    }
    
    private IQueryable<UserComment> Published => _table.Where(c => c.status == CommentStatus.Published);

    public async Task<IEnumerable<UserComment>> GetAllByEventId(string id)
    {
        // an update moves the row so the order has to be explicit
        return await Published.AsNoTracking().Where(u => u.event_id == id)
            .OrderByDescending(u => u.added_at).ThenByDescending(u => u.id)
            .ToListAsync();
    }

    // stored event ids keep the casing the client sent
    private IQueryable<UserComment> OfEvent(string eventId)
    {
        var id = eventId.ToLowerInvariant();
        return _table.Where(c => c.event_id.ToLower() == id);
    }

    public Task<List<string>> GetAuthorIdsByEventIdAsync(string eventId, CancellationToken cancellationToken) =>
        OfEvent(eventId).Select(c => c.user_id).Distinct().ToListAsync(cancellationToken);

    public Task<int> DeleteByEventIdAsync(string eventId, CancellationToken cancellationToken) =>
        OfEvent(eventId).ExecuteDeleteAsync(cancellationToken);

    public async Task<IEnumerable<UserComment>> GetAllByUserId(string id)
    {
        return await Published.AsNoTracking().Where(u => u.user_id == id).ToListAsync();
    }

    public Task<int[]> GetPublishedIdsByUserId(string id) =>
        Published.Where(c => c.user_id == id).Select(c => c.id).ToArrayAsync();

    public async Task<IEnumerable<UserComment>> GetPublishedByUserAndEvent(string userId, string eventId)
    {
        return await Published.AsNoTracking().Where(c => c.user_id == userId && c.event_id == eventId).ToListAsync();
    }

    public Task<List<AwaitingComment>> GetAwaitingByUserId(string userId, string? eventId = null)
    {
        var query = _table.AsNoTracking().Where(c => c.user_id == userId
            && (c.status == CommentStatus.Pending || c.status == CommentStatus.InReview));
        if (eventId is not null)
            query = query.Where(c => c.event_id == eventId);

        // added_at holds only a date so the waiting time comes from the request or the hold
        return query.Select(c => new AwaitingComment(c, _context.ModerationOutbox
                .Where(request => request.moderation_attempt_id == c.current_moderation_attempt_id)
                .Select(request => (DateTime?)request.created_at)
                .FirstOrDefault() ?? c.held_at))
            .ToListAsync();
    }

    // the wait is timed as the author sees it and a comment with neither time is overdue
    public Task<long> CountPendingSinceBeforeAsync(DateTime cutoff, CancellationToken cancellationToken) =>
        _table.LongCountAsync(c => c.status == CommentStatus.Pending
            && (c.held_at == null || c.held_at < cutoff)
            && !_context.ModerationOutbox.Any(request =>
                request.moderation_attempt_id == c.current_moderation_attempt_id
                && request.created_at >= cutoff), cancellationToken);

    public Task<UserInfoAndComment?> GetUserInfoByCommentId(int commentId)
    {
        var comment = Published
            .AsNoTracking()
            .Where(c => c.id == commentId)
            .Join(
                _context.UserProfiles,
                c => c.user_id,
                up => up.user_id,
                (c, up) => new UserInfoAndComment
                {
                    UserId = up.user_id,
                    FirstName = up.first_name,
                    LastName = up.last_name,
                    Comment = c.comment
                })
            .FirstOrDefaultAsync();

        return comment;
    }

    public async Task<PagedList<UserComment>> GetAllPaginatedAsync(UserCommentParameters parameters,
        ISortHelper<UserComment> sortHelper)
    {
        var query = Published;
        
        if(!string.IsNullOrEmpty(parameters.user_id))
            query = query.Where(u => u.user_id.Contains(parameters.user_id));
        if(!string.IsNullOrEmpty(parameters.event_id))
            query = query.Where(u => u.event_id == parameters.event_id);
        if(parameters.rating.HasValue)
            query = query.Where(u => u.rating == parameters.rating);
        
        query = sortHelper.UseSort(query, parameters.OrderBy);
        
        return await PagedList<UserComment>.ToPagedListAsync(query.AsNoTracking(), parameters.PageNumber, parameters.PageSize);
    }

    public async Task<PagedList<UserComment>> GetForAdminAsync(AdminCommentParameters parameters,
        CancellationToken cancellationToken)
    {
        var query = _table.AsNoTracking().Include(c => c.user).AsQueryable();

        if (!string.IsNullOrWhiteSpace(parameters.EventId))
            query = query.Where(c => c.event_id == parameters.EventId);
        if (!string.IsNullOrWhiteSpace(parameters.AuthorId))
            query = query.Where(c => c.user_id == parameters.AuthorId);
        if (parameters.Status is { } status)
            query = query.Where(c => c.status == status);
        if (parameters.Rating is { } rating)
            query = query.Where(c => c.rating == rating);
        if (parameters.From is { } from)
        {
            var start = from.ToDateTime(TimeOnly.MinValue);
            query = query.Where(c => c.added_at >= start);
        }
        if (parameters.To is { } to)
        {
            var end = to.ToDateTime(TimeOnly.MaxValue);
            query = query.Where(c => c.added_at <= end);
        }
        if (!string.IsNullOrWhiteSpace(parameters.Search))
        {
            var term = parameters.Search.Trim().ToLower();
            query = query.Where(c => c.comment.ToLower().Contains(term));
        }

        // added_at is stored as a date, so the id breaks ties within a day.
        query = parameters.Sort == AdminCommentParameters.OldestFirst
            ? query.OrderBy(c => c.added_at).ThenBy(c => c.id)
            : query.OrderByDescending(c => c.added_at).ThenByDescending(c => c.id);

        return await PagedList<UserComment>.ToPagedListAsync(query, parameters.Page, parameters.PageSize,
            cancellationToken);
    }

    public async Task<bool> SetModerationDecisionAsync(int id, int version, CommentStatus[] allowedFrom,
        CommentStatus to,
        string actorId, DateTime decidedAt, string? reasonCode, string? note, bool endsAttempt,
        CancellationToken cancellationToken)
    {
        var updated = await _table
            .Where(c => c.id == id && c.version == version && allowedFrom.Contains(c.status))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(c => c.status, to)
                .SetProperty(c => c.decision_source, CommentDecisionSource.Admin)
                .SetProperty(c => c.decision_actor_id, actorId)
                .SetProperty(c => c.decision_at, decidedAt)
                .SetProperty(c => c.decision_reason_code, reasonCode)
                .SetProperty(c => c.decision_note, note)
                // a result for an ended attempt is ignored
                .SetProperty(c => c.current_moderation_attempt_id,
                    c => endsAttempt ? null : c.current_moderation_attempt_id), cancellationToken);
        return updated == 1;
    }

    // writing the row back unchanged locks it so the text and status hold until commit
    public async Task<bool> LockPendingAsync(int id, CancellationToken cancellationToken)
    {
        var locked = await _table
            .Where(c => c.id == id && c.status == CommentStatus.Pending)
            .ExecuteUpdateAsync(setters => setters.SetProperty(c => c.status, c => c.status), cancellationToken);
        return locked == 1;
    }

    public async Task<bool> ApplyModelJudgementAsync(int id, Guid attemptId, int version, ModelJudgement judgement,
        CancellationToken cancellationToken)
    {
        var updated = await _table
            .Where(c => c.id == id && c.status == CommentStatus.Pending
                        && c.current_moderation_attempt_id == attemptId && c.version == version)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(c => c.status, judgement.Status)
                .SetProperty(c => c.decision_source, CommentDecisionSource.AiPolicy)
                .SetProperty(c => c.decision_actor_id, (string?)null)
                .SetProperty(c => c.decision_at, judgement.JudgedAt)
                .SetProperty(c => c.decision_reason_code, judgement.ReasonCode)
                .SetProperty(c => c.decision_note, (string?)null)
                .SetProperty(c => c.toxicity_score, judgement.ToxicityScore)
                .SetProperty(c => c.hate_probability, judgement.HateProbability)
                .SetProperty(c => c.offensive_probability, judgement.OffensiveProbability)
                .SetProperty(c => c.neither_probability, judgement.NeitherProbability)
                .SetProperty(c => c.model_label, judgement.Label)
                .SetProperty(c => c.model_version, judgement.ModelVersion)
                .SetProperty(c => c.policy_version, judgement.PolicyVersion)
                .SetProperty(c => c.judged_at, judgement.JudgedAt), cancellationToken);
        return updated == 1;
    }
}
