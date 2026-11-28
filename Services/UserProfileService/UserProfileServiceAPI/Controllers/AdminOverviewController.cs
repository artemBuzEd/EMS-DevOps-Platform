using BLL.DTOs.Responce;
using BLL.Services.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace WebApplication1.Controllers;

[ApiController]
[Authorize(Roles = "admin")]
[Route("api/users/admin/overview-counts")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class AdminOverviewController(IAdminOverviewService overview) : ControllerBase
{
    [HttpGet]
    public Task<UserOverviewCounts> GetCounts(CancellationToken cancellationToken) =>
        overview.GetCountsAsync(cancellationToken);
}
