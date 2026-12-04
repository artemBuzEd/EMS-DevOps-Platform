using BLL.DTOs.Responce;
using BLL.Services.Contracts;
using DAL.Entities.HelpModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace WebApplication1.Controllers;

[ApiController]
[Authorize(Roles = "admin")]
[Route("api/users/admin/users")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class AdminUsersController(IUserProfileService users) : ControllerBase
{
    [HttpGet]
    public Task<PagedResponse<AdminUserResponse>> GetUsers(
        [FromQuery] AdminUserParameters parameters, CancellationToken cancellationToken) =>
        users.GetForAdminAsync(parameters, cancellationToken);
}
