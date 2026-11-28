using BLL.DTOs.Responce;
using BLL.Services.Contracts;
using DAL.Entities.HelpModels;
using DAL.UoW;

namespace BLL.Services;

public class AdminCommentService(IUnitOfWork unitOfWork) : IAdminCommentService
{
    public async Task<PagedResponse<AdminCommentResponse>> GetCommentsAsync(
        AdminCommentParameters parameters, CancellationToken cancellationToken)
    {
        var comments = await unitOfWork.UserCommentRepository.GetForAdminAsync(parameters, cancellationToken);
        var items = comments
            .Select(c => new AdminCommentResponse(c.id, c.user_id, c.user.first_name, c.user.last_name,
                c.event_id, c.comment, c.rating, c.added_at))
            .ToList();

        return new PagedResponse<AdminCommentResponse>(
            items, comments.TotalCount, comments.CurrentPage, comments.PageSize);
    }
}
