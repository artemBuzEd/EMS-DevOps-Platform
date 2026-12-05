using BLL.DTOs.Responce;
using BLL.Services.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace WebApplication1.Controllers;

[ApiController]
[Authorize(Roles = "admin")]
[Route("api/users/admin/events/{eventId}/dependents")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class AdminEventDependentsController(IAdminEventDependentsService dependents) : ControllerBase
{
    [HttpGet]
    public Task<EventDependents> GetDependents(string eventId, CancellationToken cancellationToken) =>
        dependents.GetAsync(eventId, cancellationToken);
}
