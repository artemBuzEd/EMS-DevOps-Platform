using System.Security.Claims;
using BLL.DTOs.Request.ModerationPolicy;
using BLL.DTOs.Responce;
using BLL.Services.Contracts;
using DAL.Entities.HelpModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace WebApplication1.Controllers;

[ApiController]
[Authorize(Roles = "admin")]
[Route("api/users/admin/moderation-policy")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class AdminModerationPolicyController(IAdminModerationPolicyService policies) : ControllerBase
{
    [HttpGet]
    public Task<ModerationPolicyResponse> Get(CancellationToken cancellationToken) =>
        policies.GetAsync(cancellationToken);

    [HttpPut]
    public async Task<ActionResult<ModerationPolicyResponse>> Update(
        UpdateModerationPolicyRequest request, CancellationToken cancellationToken)
    {
        var actorId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrEmpty(actorId))
            return Unauthorized();

        var result = await policies.UpdateAsync(request, actorId, cancellationToken);
        return result.Saved ? result.Policy : Conflict(result.Policy);
    }

    [HttpGet("history")]
    public Task<PagedResponse<ModerationPolicyChangeResponse>> GetHistory(
        [FromQuery] ModerationPolicyHistoryParameters parameters, CancellationToken cancellationToken) =>
        policies.GetHistoryAsync(parameters, cancellationToken);
}
