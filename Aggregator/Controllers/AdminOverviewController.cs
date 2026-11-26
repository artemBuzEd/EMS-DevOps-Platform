using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace Aggregator.Controllers;

[ApiController]
[Authorize(Roles = "admin")]
[Route("api/aggregated/admin/overview")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class AdminOverviewController(IHttpClientFactory httpClientFactory, ILogger<AdminOverviewController> logger)
    : ControllerBase
{
    [HttpGet]
    public async Task<AdminOverviewResponse> GetOverview(CancellationToken cancellationToken)
    {
        var userCounts = GetCountsAsync<UserCounts>("UserProfileService", "/api/users/admin/overview-counts", cancellationToken);
        var eventCounts = GetCountsAsync<EventCounts>("EventCatalogService", "/api/events/admin/overview-counts", cancellationToken);
        var venueCounts = GetCountsAsync<VenueCounts>("VenueService", "/api/venue/admin/overview-counts", cancellationToken);

        await Task.WhenAll(userCounts, eventCounts, venueCounts);

        var users = await userCounts;
        var events = await eventCounts;
        var venues = await venueCounts;
        return new AdminOverviewResponse(users?.TotalUsers, events?.TotalEvents, events?.UpcomingEvents,
            venues?.TotalVenues, users?.TotalComments, users?.CommentsLast7Days);
    }

    private async Task<T?> GetCountsAsync<T>(string service, string path, CancellationToken cancellationToken) where T : class
    {
        using var client = httpClientFactory.CreateClient(service);
        try
        {
            return await client.GetFromJsonAsync<T>(path, cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or NotSupportedException
                                   or BrokenCircuitException or TimeoutRejectedException
                                   || ex is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Overview counts unavailable from {Service}", service);
            return null;
        }
    }

    private sealed record UserCounts(
        [property: JsonRequired] long TotalUsers,
        [property: JsonRequired] long TotalComments,
        [property: JsonRequired] long CommentsLast7Days);

    private sealed record EventCounts([property: JsonRequired] long TotalEvents, [property: JsonRequired] long UpcomingEvents);
    private sealed record VenueCounts([property: JsonRequired] long TotalVenues);
}

public sealed record AdminOverviewResponse(
    long? TotalUsers, long? TotalEvents, long? UpcomingEvents, long? TotalVenues, long? TotalComments, long? CommentsLast7Days);
