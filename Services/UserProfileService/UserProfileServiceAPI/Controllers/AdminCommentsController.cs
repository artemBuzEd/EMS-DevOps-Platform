using BLL.DTOs.Responce;
using BLL.Services.Contracts;
using DAL.Entities.HelpModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace WebApplication1.Controllers;

[ApiController]
[Authorize(Roles = "admin")]
[Route("api/users/admin/comments")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class AdminCommentsController(IAdminCommentService comments) : ControllerBase
{
    [HttpGet]
    public Task<PagedResponse<AdminCommentResponse>> GetComments(
        [FromQuery] AdminCommentParameters parameters, CancellationToken cancellationToken) =>
        comments.GetCommentsAsync(parameters, cancellationToken);
}
