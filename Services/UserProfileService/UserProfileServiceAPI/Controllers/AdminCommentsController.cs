using System.Security.Claims;
using BLL.DTOs.Request.UserComment;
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

    [HttpPost("reject")]
    public async Task<ActionResult<CommentModerationResult>> Reject(
        RejectCommentsRequest request, CancellationToken cancellationToken)
    {
        var actorId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrEmpty(actorId))
            return Unauthorized();

        return await comments.RejectAsync(request, actorId, cancellationToken);
    }

    [HttpPost("approve")]
    public async Task<ActionResult<CommentModerationResult>> Approve(
        ApproveCommentsRequest request, CancellationToken cancellationToken)
    {
        var actorId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrEmpty(actorId))
            return Unauthorized();

        return await comments.ApproveAsync(request, actorId, cancellationToken);
    }

    [HttpPost("retry")]
    public async Task<ActionResult<CommentModerationResult>> Retry(
        RetryCommentsRequest request, CancellationToken cancellationToken)
    {
        var actorId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrEmpty(actorId))
            return Unauthorized();

        return await comments.RetryAsync(request, actorId, cancellationToken);
    }

    [HttpPost("release")]
    public async Task<ActionResult<CommentModerationResult>> Release(
        ReleaseCommentsRequest request, CancellationToken cancellationToken)
    {
        var actorId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrEmpty(actorId))
            return Unauthorized();

        return await comments.ReleaseAsync(request, actorId, cancellationToken);
    }

    [HttpPost("{id:int}/restore")]
    public async Task<ActionResult<CommentModerationResult>> Restore(
        int id, RestoreCommentRequest request, CancellationToken cancellationToken)
    {
        var actorId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrEmpty(actorId))
            return Unauthorized();

        return await comments.RestoreAsync(id, request.Version, actorId, cancellationToken);
    }
}
