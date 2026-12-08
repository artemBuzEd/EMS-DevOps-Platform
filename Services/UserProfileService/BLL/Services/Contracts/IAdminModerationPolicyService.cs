using BLL.DTOs.Request.ModerationPolicy;
using BLL.DTOs.Responce;
using DAL.Entities.HelpModels;

namespace BLL.Services.Contracts;

public interface IAdminModerationPolicyService
{
    Task<ModerationPolicyResponse> GetAsync(CancellationToken cancellationToken);

    Task<ModerationPolicyUpdateResult> UpdateAsync(UpdateModerationPolicyRequest request, string actorId,
        CancellationToken cancellationToken);

    Task<PagedResponse<ModerationPolicyChangeResponse>> GetHistoryAsync(ModerationPolicyHistoryParameters parameters,
        CancellationToken cancellationToken);
}
