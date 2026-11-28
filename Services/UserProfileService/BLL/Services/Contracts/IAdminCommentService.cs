using BLL.DTOs.Responce;
using DAL.Entities.HelpModels;

namespace BLL.Services.Contracts;

public interface IAdminCommentService
{
    Task<PagedResponse<AdminCommentResponse>> GetCommentsAsync(
        AdminCommentParameters parameters, CancellationToken cancellationToken);
}
