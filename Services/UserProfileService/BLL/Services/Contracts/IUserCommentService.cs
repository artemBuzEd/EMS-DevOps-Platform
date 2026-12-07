using BLL.DTOs.Request.UserComment;
using BLL.DTOs.Responce;
using DAL.Entities.HelpModels;
using DAL.Helpers;

namespace BLL.Services.Contracts;

public interface IUserCommentService
{
    Task<IEnumerable<UserCommentResponceDTO>> GetAllByEventId(string eventId);
    Task<IEnumerable<UserCommentResponceDTO>> GetAllByUserId(string userId, string? viewerId);
    Task<IEnumerable<UserCommentResponceDTO>> GetOwnByEventId(string userId, string eventId);
    Task<UserInfoFromCommentResponceDTO> GetUserInfoFromCommentId(int commentId);
    Task<UserCommentResponceDTO> GetById(int commentId);
    Task<UserCommentResponceDTO> CreateAsync(string userId, UserCommentCreateRequestDTO dto, string? correlationId,
        CancellationToken cancellationToken = default);
    Task UpdateAsync(int commentId, string userId, UserCommentUpdateRequestDTO dto, string? correlationId,
        CancellationToken cancellationToken = default);
    Task<PagedList<UserCommentResponceDTO>> GetAllPaginated(UserCommentParameters parameters);
    Task DeleteAsync(int commentId, string userId, bool isAdmin, CancellationToken cancellationToken = default);
    Task InvalidateAuthorCommentsAsync(string authorId);
}
