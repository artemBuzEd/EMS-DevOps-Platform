using System.Security.Claims;
using BLL.DTOs.Request.UserProfile;
using BLL.DTOs.Responce;
using BLL.Services.Contracts;
using DAL.Entities.HelpModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace WebApplication1.Controllers;

[ApiController]
[Authorize(Roles = "admin")]
[Route("api/users/admin/users")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class AdminUsersController(IUserProfileService users, IAdminUserService adminUsers) : ControllerBase
{
    [HttpGet]
    public Task<PagedResponse<AdminUserResponse>> GetUsers(
        [FromQuery] AdminUserParameters parameters, CancellationToken cancellationToken) =>
        users.GetForAdminAsync(parameters, cancellationToken);

    [HttpPost("{userId}/suspend")]
    public Task<ActionResult<AdminUserResponse>> Suspend(
        string userId,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] SuspendUserRequest? request,
        CancellationToken cancellationToken) =>
        AsAdmin(adminId => adminUsers.SuspendAsync(adminId, userId, request?.Reason, cancellationToken));

    [HttpPost("{userId}/unsuspend")]
    public Task<ActionResult<AdminUserResponse>> Unsuspend(string userId, CancellationToken cancellationToken) =>
        AsAdmin(adminId => adminUsers.UnsuspendAsync(adminId, userId, cancellationToken));

    [HttpPost("{userId}/resync")]
    public Task<ActionResult<AdminUserResponse>> Resync(string userId, CancellationToken cancellationToken) =>
        AsAdmin(adminId => adminUsers.ResyncAsync(adminId, userId, cancellationToken));

    [HttpPost("{userId}/organizer/grant")]
    public Task<ActionResult<AdminUserResponse>> GrantOrganizer([FromRoute] string userId, CancellationToken cancellationToken) =>
        AsAdmin(adminId => adminUsers.SetOrganizerAsync(adminId, userId, grant: true, cancellationToken));

    [HttpPost("{userId}/organizer/revoke")]
    public Task<ActionResult<AdminUserResponse>> RevokeOrganizer([FromRoute] string userId, CancellationToken cancellationToken) =>
        AsAdmin(adminId => adminUsers.SetOrganizerAsync(adminId, userId, grant: false, cancellationToken));

    private async Task<ActionResult<AdminUserResponse>> AsAdmin(Func<string, Task<AdminUserResponse>> action)
    {
        var adminId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrEmpty(adminId))
            return Unauthorized();

        return await action(adminId);
    }
}
