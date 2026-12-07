using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Aggregator.DTOs;
using Aggregator.Services;
using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace Aggregator.Controllers;

[ApiController]
[Authorize(Roles = "admin")]
[Route("api/aggregated/admin/comments")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class AdminCommentsController(
    IHttpClientFactory httpClientFactory,
    AggregatorGrpcService grpcService,
    ILogger<AdminCommentsController> logger)
    : ControllerBase
{
    // Titles are optional, so a slow EventCatalog must not hold the comments back for long.
    private static readonly TimeSpan TitleLookupTimeout = TimeSpan.FromSeconds(5);

    [HttpGet]
    public async Task<ActionResult<AdminCommentsResponse>> GetComments(CancellationToken cancellationToken)
    {
        // The query string passes through, so UserProfileService alone defines and validates the filters.
        var path = "/api/users/admin/comments" + Request.QueryString.ToUriComponent();
        using var client = httpClientFactory.CreateClient("UserProfileService");
        CommentList list;
        try
        {
            using var response = await client.GetAsync(path, cancellationToken);
            if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized
                or HttpStatusCode.Forbidden)
                return StatusCode((int)response.StatusCode);

            response.EnsureSuccessStatusCode();
            list = await response.Content.ReadFromJsonAsync<CommentList>(cancellationToken)
                   ?? throw new JsonException("The comment list was null.");
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or NotSupportedException
                                   or BrokenCircuitException or TimeoutRejectedException
                                   || ex is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Comments unavailable from UserProfileService");
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        var titles = await GetTitlesAsync(list.Items.Select(c => c.EventId).Where(IsEventId), cancellationToken);
        var rows = list.Items.Select(comment => ToRow(comment, titles)).ToList();

        return new AdminCommentsResponse(rows, list.TotalCount, list.Page, list.PageSize);
    }

    // Null means EventCatalog couldn't be asked.
    private async Task<Dictionary<string, string>?> GetTitlesAsync(
        IEnumerable<string> eventIds, CancellationToken cancellationToken)
    {
        try
        {
            var titles = await grpcService.GetEventTitlesByIdsAsync(
                eventIds, DateTime.UtcNow.Add(TitleLookupTimeout), cancellationToken);
            return new Dictionary<string, string>(titles, StringComparer.OrdinalIgnoreCase);
        }
        catch (RpcException ex)
        {
            logger.LogWarning(ex, "Event titles unavailable from EventCatalogService");
            return null;
        }
    }

    private static bool IsEventId(string id) => id.Length == 24 && id.All(char.IsAsciiHexDigit);

    private static AdminCommentRow ToRow(Comment comment, Dictionary<string, string>? titles)
    {
        string? title = null;
        var state = EventState.Unknown;
        if (!IsEventId(comment.EventId))
            state = EventState.Deleted;
        else if (titles is not null)
            state = titles.TryGetValue(comment.EventId, out title) ? EventState.Found : EventState.Deleted;

        return new AdminCommentRow(comment.Id, comment.AuthorId, comment.AuthorFirstName, comment.AuthorLastName,
            comment.EventId, comment.Text, comment.Rating, comment.AddedAt, comment.Status, comment.Version,
            comment.ReasonCode,
            comment.ModelLabel, comment.ToxicityScore, comment.HateProbability, comment.ModelVersion,
            title, state);
    }

    private sealed record CommentList(
        [property: JsonRequired] IReadOnlyList<Comment> Items,
        [property: JsonRequired] int TotalCount,
        [property: JsonRequired] int Page,
        [property: JsonRequired] int PageSize);

    private sealed record Comment(
        [property: JsonRequired] int Id,
        [property: JsonRequired] string AuthorId,
        [property: JsonRequired] string AuthorFirstName,
        [property: JsonRequired] string AuthorLastName,
        [property: JsonRequired] string EventId,
        [property: JsonRequired] string Text,
        [property: JsonRequired] int Rating,
        [property: JsonRequired] DateTime AddedAt,
        [property: JsonRequired] string Status,
        [property: JsonRequired] int Version,
        string? ReasonCode,
        string? ModelLabel,
        double? ToxicityScore,
        double? HateProbability,
        string? ModelVersion);
}
