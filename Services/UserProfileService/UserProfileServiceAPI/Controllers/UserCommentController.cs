using System.Security.Claims;
using BLL.DTOs.Request.UserComment;
using BLL.DTOs.Responce;
using BLL.Services.Contracts;
using DAL.Entities.HelpModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace WebApplication1.Controllers;

[Authorize]
[ApiController]
[Route("api/users/[controller]")]
public class UserCommentController : ControllerBase
{
    private readonly IUserCommentService _userCommentService;

    public UserCommentController(IUserCommentService userCommentService)
    {
        _userCommentService = userCommentService;
    }

    [AllowAnonymous]
    [HttpGet("ByEventId/{eventId}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> GetAllByEventId(string eventId)
    {
        var comments = await _userCommentService.GetAllByEventId(eventId);
        return Ok(comments);
    }

    [AllowAnonymous]
    [HttpGet("ByUserId/{userId}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> GetAllByUserId(string userId)
    {
        var viewerId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var comments = await _userCommentService.GetAllByUserId(userId, viewerId);
        return Ok(comments);
    }

    [HttpGet("mine")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetMine([FromQuery] string eventId)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrEmpty(userId))
            return Unauthorized();

        return Ok(await _userCommentService.GetOwnByEventId(userId, eventId));
    }

    [AllowAnonymous]
    [HttpGet("userInfoByComment/{commentId:int}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> GetUserInfoFromCommentId(int commentId)
    {
        var comment = await _userCommentService.GetUserInfoFromCommentId(commentId);
        return Ok(comment);
    }

    [AllowAnonymous]
    [HttpGet("{commentId:int}"), ActionName("GetByCommentId")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> GetByCommentId(int commentId)
    {
        var comment = await _userCommentService.GetById(commentId);
        return Ok(comment);
    }
    
    [HttpPost]
    [ProducesResponseType(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> CreateComment([FromBody] UserCommentCreateRequestDTO dto,
        CancellationToken cancellationToken)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrEmpty(userId))
            return Unauthorized();

        var correlationId = Request.Headers["X-Correlation-Id"].FirstOrDefault();
        var comment = await _userCommentService.CreateAsync(userId, dto, correlationId, cancellationToken);
        return CreatedAtAction(nameof(GetByCommentId), new {commentId = comment.id}, comment);
    }
    
    [HttpPut("{commentId:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> UpdateComment(int commentId, [FromBody] UserCommentUpdateRequestDTO dto,
        CancellationToken cancellationToken)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrEmpty(userId))
            return Unauthorized();

        var correlationId = Request.Headers["X-Correlation-Id"].FirstOrDefault();
        await _userCommentService.UpdateAsync(commentId, userId, dto, correlationId, cancellationToken);
        return NoContent();
    }
    
    [HttpDelete("{commentId:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> DeleteComment(int commentId, CancellationToken cancellationToken)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrEmpty(userId))
            return Unauthorized();

        await _userCommentService.DeleteAsync(commentId, userId, User.IsInRole("admin"), cancellationToken);
        return NoContent();
    }

    [AllowAnonymous]
    [HttpGet("paginated")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> GetPaginated([FromQuery] UserCommentParameters parameters)
    {
        var result = await _userCommentService.GetAllPaginated(parameters);
        return Ok(result);
    }
}
