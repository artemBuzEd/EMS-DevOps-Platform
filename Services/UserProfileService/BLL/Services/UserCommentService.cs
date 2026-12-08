using BLL.DTOs.Request.UserComment;
using BLL.DTOs.Responce;
using BLL.Exceptions;
using BLL.Moderation;
using BLL.Services.Contracts;
using Common;
using DAL.Entities;
using DAL.Entities.HelpModels;
using DAL.Helpers;
using DAL.UoW;
using Mapster;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;


namespace BLL.Services;

public class UserCommentService : IUserCommentService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IDistributedCache _cache;

    private readonly ILogger<UserCommentService> _logger;

    public UserCommentService(IUnitOfWork unitOfWork, IDistributedCache cache, ILogger<UserCommentService> logger)
    {
        _unitOfWork = unitOfWork;
        _cache = cache;
        _logger = logger;
    }
    
    public async Task<IEnumerable<UserCommentResponceDTO>> GetAllByEventId(string eventId)
    {
        var allComments = await _unitOfWork.UserCommentRepository.GetAllByEventId(eventId);
        return allComments.Adapt<IEnumerable<UserCommentResponceDTO>>();
    }

    public async Task<IEnumerable<UserCommentResponceDTO>> GetAllByUserId(string userId, string? viewerId)
    {
        // read before the published list so a comment published in between is not lost
        var awaiting = userId == viewerId ? await GetAwaitingAsync(userId) : [];
        return Merge(await GetPublishedByUserIdAsync(userId), awaiting);
    }

    public async Task<IEnumerable<UserCommentResponceDTO>> GetOwnByEventId(string userId, string eventId)
    {
        var awaiting = await GetAwaitingAsync(userId, eventId);
        var published = await _unitOfWork.UserCommentRepository.GetPublishedByUserAndEvent(userId, eventId);
        return Merge(published.Adapt<List<UserCommentResponceDTO>>(), awaiting);
    }

    // only published comments are cached so the cache can never show another caller an awaiting one
    private async Task<List<UserCommentResponceDTO>> GetPublishedByUserIdAsync(string userId)
    {
        string cacheKey = AuthorCommentsCacheKey(userId);
        var repository = _unitOfWork.UserCommentRepository;
        var cacheHit = true;

        var allComments = await _cache.GetOrCreateAsync(cacheKey, _ =>
        {
            cacheHit = false;
            return repository.GetAllByUserId(userId);
        });

        // A concurrent cache fill can outlive invalidation so verify visibility in the database
        if (cacheHit)
        {
            var publishedIds = await repository.GetPublishedIdsByUserId(userId);
            if (!publishedIds.ToHashSet().SetEquals(allComments!.Select(c => c.id)))
            {
                await InvalidateAuthorCommentsAsync(userId);
                allComments = await repository.GetAllByUserId(userId);
            }
        }
        
        return allComments.Adapt<List<UserCommentResponceDTO>>();
    }

    private async Task<List<UserCommentResponceDTO>> GetAwaitingAsync(string userId, string? eventId = null)
    {
        var awaiting = await _unitOfWork.UserCommentRepository.GetAwaitingByUserId(userId, eventId);
        return awaiting.Select(item =>
        {
            var response = item.Comment.Adapt<UserCommentResponceDTO>();
            response.awaiting_since = item.Since is { } since
                ? DateTime.SpecifyKind(since, DateTimeKind.Utc)
                : null;
            return response;
        }).ToList();
    }

    private static List<UserCommentResponceDTO> Merge(
        List<UserCommentResponceDTO> published, List<UserCommentResponceDTO> awaiting) =>
        published.Concat(awaiting.ExceptBy(published.Select(c => c.id), c => c.id))
            .OrderByDescending(c => c.added_at).ThenByDescending(c => c.id)
            .ToList();

    public async Task<UserInfoFromCommentResponceDTO> GetUserInfoFromCommentId(int commentId)
    {
        var userInfoAndComment = await _unitOfWork.UserCommentRepository.GetUserInfoByCommentId(commentId)
            ?? throw CommentNotFound(commentId);
        return userInfoAndComment.Adapt<UserInfoFromCommentResponceDTO>();
    }

    public async Task<UserCommentResponceDTO> GetById(int commentId)
    {
        var comment = await GetPublishedCommentAsync(commentId);
        return comment.Adapt<UserCommentResponceDTO>();
    }

    public async Task<UserCommentResponceDTO> CreateAsync(string userId, UserCommentCreateRequestDTO dto,
        string? correlationId, CancellationToken cancellationToken = default)
    {
        var commentToCreate = dto.Adapt<UserComment>();
        commentToCreate.user_id = userId;
        var now = DateTime.UtcNow;
        try
        {
            await _unitOfWork.BeginTransactionAsync(cancellationToken);
            var policy = await _unitOfWork.ModerationRepository.GetPolicyAsync(cancellationToken);
            commentToCreate.EnterModeration(policy, now);
            await _unitOfWork.UserCommentRepository.CreateAsync(commentToCreate);
            await _unitOfWork.CompleteAsync(cancellationToken);
            // the request carries the comment id so it is built after the first save
            QueueModerationRequest(commentToCreate, correlationId, now);
            await _unitOfWork.CompleteAsync(cancellationToken);
            await _unitOfWork.CommitTransactionAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            await _unitOfWork.RollbackTransactionAsync(cancellationToken);
            throw new ApplicationException("Error creating user comment: " + ex.Message);
        }

        await InvalidateAuthorCommentsAsync(commentToCreate.user_id);
        var response = commentToCreate.Adapt<UserCommentResponceDTO>();
        response.awaiting_since = commentToCreate.status == CommentStatus.Pending ? now : null;
        return response;
    }

    public async Task UpdateAsync(int commentId, string userId, UserCommentUpdateRequestDTO dto,
        string? correlationId, CancellationToken cancellationToken = default)
    {
        // a model result or an admin decision can land between the load and the save so try once more
        if (!await TryUpdateAsync(commentId, userId, dto, correlationId, cancellationToken)
            && !await TryUpdateAsync(commentId, userId, dto, correlationId, cancellationToken))
            throw AwaitingReview();

        await InvalidateAuthorCommentsAsync(userId);
    }

    // false means the comment changed under us and nothing was saved
    private async Task<bool> TryUpdateAsync(int commentId, string userId, UserCommentUpdateRequestDTO dto,
        string? correlationId, CancellationToken cancellationToken)
    {
        var comment = RequireEditable(
            await _unitOfWork.UserCommentRepository.GetByIdAsync(commentId), userId, commentId);
        if (comment.user_id != userId)
            throw new ForbiddenException("Only the author can edit this comment.");

        var textChanged = comment.comment != dto.comment;
        dto.Adapt(comment);
        comment.is_changed = true;

        try
        {
            await _unitOfWork.BeginTransactionAsync(cancellationToken);
            if (textChanged)
            {
                var now = DateTime.UtcNow;
                var policy = await _unitOfWork.ModerationRepository.GetPolicyAsync(cancellationToken);
                comment.ResetForNewText(policy, now);
                QueueModerationRequest(comment, correlationId, now);
            }
            await _unitOfWork.CompleteAsync(cancellationToken);
            await _unitOfWork.CommitTransactionAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            _unitOfWork.DiscardChanges();
            return false;
        }
        catch (Exception ex)
        {
            await _unitOfWork.RollbackTransactionAsync(cancellationToken);
            throw new ApplicationException("Error updating user comment: " + ex.Message);
        }
    }

    public async Task<PagedList<UserCommentResponceDTO>> GetAllPaginated(UserCommentParameters parameters)
    {
        var pagedList = await _unitOfWork.UserCommentRepository.GetAllPaginatedAsync(parameters, new SortHelper<UserComment>());
        
        var mapped = pagedList.Select(p => p.Adapt<UserCommentResponceDTO>()).ToList();
        
        return new PagedList<UserCommentResponceDTO>(mapped, pagedList.TotalCount,pagedList.CurrentPage, pagedList.PageSize);
    }

    public async Task DeleteAsync(int commentId, string userId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var comment = await _unitOfWork.UserCommentRepository.GetByIdAsync(commentId);
        RefuseWhileAwaitingReview(comment, userId);
        if (comment is not null && comment.user_id != userId &&
            (isAdmin || comment.status == CommentStatus.Published))
            throw new ForbiddenException("Only the author can delete this comment.");

        var commentToDelete = RequirePublished(comment, commentId);

        try
        {
            await _unitOfWork.BeginTransactionAsync(cancellationToken);
            await _unitOfWork.UserCommentRepository.DeleteAsync(commentToDelete);
            await _unitOfWork.CompleteAsync(cancellationToken);
            await _unitOfWork.CommitTransactionAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw CommentNotFound(commentId);
        }
        catch (Exception ex)
        {
            await _unitOfWork.RollbackTransactionAsync(cancellationToken);
            throw new ApplicationException("Error deleting user comment: " + ex.Message);
        }

        await InvalidateAuthorCommentsAsync(commentToDelete.user_id);
    }
    
    // only a comment with an attempt is waiting for the model
    private void QueueModerationRequest(UserComment comment, string? correlationId, DateTime requestedAt)
    {
        if (comment.current_moderation_attempt_id is null)
            return;

        _unitOfWork.ModerationRepository.AddRequest(ModerationRequests.For(comment, correlationId, requestedAt));
    }

    private static string AuthorCommentsCacheKey(string authorId) => $"userComments_userId:{authorId}";

    public async Task InvalidateAuthorCommentsAsync(string authorId)
    {
        try
        {
            await _cache.RemoveAsync(AuthorCommentsCacheKey(authorId));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not invalidate cached comments for author {AuthorId}", authorId);
        }
    }

    private async Task<UserComment> GetPublishedCommentAsync(int commentId) =>
        RequirePublished(await _unitOfWork.UserCommentRepository.GetByIdAsync(commentId), commentId);

    private static UserComment RequirePublished(UserComment? comment, int commentId) =>
        comment is { status: CommentStatus.Published } ? comment : throw CommentNotFound(commentId);

    // others must not learn that an awaiting comment exists
    private static UserComment RequireEditable(UserComment? comment, string userId, int commentId) =>
        IsOwnAwaiting(comment, userId) ? comment! : RequirePublished(comment, commentId);

    private static bool IsOwnAwaiting(UserComment? comment, string userId) =>
        comment is not null && comment.user_id == userId && comment.status.IsAwaitingReview();

    // one message for both states so the author cannot tell them apart
    private static void RefuseWhileAwaitingReview(UserComment? comment, string userId)
    {
        if (IsOwnAwaiting(comment, userId))
            throw AwaitingReview();
    }

    private static ConflictException AwaitingReview() => new("This comment is awaiting review");

    private static NotFoundException CommentNotFound(int commentId) =>
        new($"Comment with id {commentId} not found");
}
