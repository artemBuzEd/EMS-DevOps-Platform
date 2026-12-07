using DAL.DTO;
using DAL.Entities;
using DAL.Entities.HelpModels;
using DAL.Helpers;

namespace DAL.Repositories.Contracts;

public interface IUserCommentRepository : IGenericRepository<UserComment>
{
    Task<IEnumerable<UserComment>> GetAllByEventId(string id);
    Task<List<string>> GetAuthorIdsByEventIdAsync(string eventId, CancellationToken cancellationToken);
    Task<int> DeleteByEventIdAsync(string eventId, CancellationToken cancellationToken);
    Task<IEnumerable<UserComment>> GetAllByUserId(string id);
    Task<int[]> GetPublishedIdsByUserId(string id);
    Task<IEnumerable<UserComment>> GetPublishedByUserAndEvent(string userId, string eventId);
    Task<List<AwaitingComment>> GetAwaitingByUserId(string userId, string? eventId = null);

    Task<UserInfoAndComment?> GetUserInfoByCommentId(int id);
    Task<PagedList<UserComment>> GetAllPaginatedAsync(UserCommentParameters parameters, ISortHelper<UserComment> sortHelper);
    Task<PagedList<UserComment>> GetForAdminAsync(AdminCommentParameters parameters, CancellationToken cancellationToken);
    Task<bool> SetModerationDecisionAsync(int id, int version, CommentStatus[] allowedFrom,
        CommentStatus to,
        string actorId, DateTime decidedAt, string? reasonCode, string? note, bool endsAttempt,
        CancellationToken cancellationToken);
    Task<long> CountPendingRequestedBeforeAsync(DateTime cutoff, CancellationToken cancellationToken);
    Task<bool> LockPendingAsync(int id, CancellationToken cancellationToken);
    Task<bool> ApplyModelJudgementAsync(int id, Guid attemptId, int version, ModelJudgement judgement,
        CancellationToken cancellationToken);
}
