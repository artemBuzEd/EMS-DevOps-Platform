using System.Text;
using System.Text.Json;
using BLL.Moderation;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace UserProfileService.IntegrationTests.Infrastructure;

public static class ModerationPipeline
{
    public static async Task<bool> SendPendingRequestsAsync(this CustomWebApplicationFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<OutboxDispatcher>()
            .SendPendingAsync(CancellationToken.None);
    }

    public static async Task<ResultDisposition> DeliverResultAsync(this WebApplicationFactory<Program> factory,
        string body)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ModerationResultHandler>()
            .HandleAsync(Encoding.UTF8.GetBytes(body), CancellationToken.None);
    }

    public static async Task<SentModerationRequest> RequestForAsync(
        this CustomWebApplicationFactory factory, int commentId)
    {
        await factory.SendPendingRequestsAsync();
        return factory.Moderation.Sent.Last(request => request.CommentId == commentId);
    }

    public static async Task PublishByModelAsync(this CustomWebApplicationFactory factory, int commentId)
    {
        var request = await factory.RequestForAsync(commentId);
        await factory.DeliverResultAsync(Scored(request, hate: 0.001, offensive: 0.002, neither: 0.997));
    }

    public static string Scored(SentModerationRequest request, double hate, double offensive, double neither,
        string label = "neither", Guid? messageId = null, Guid? attemptId = null, int? version = null) =>
        Result(request, "scored", messageId, attemptId, version,
            new { hate, offensive, neither }, 1 - neither, label, error: null);

    public static string Failed(SentModerationRequest request) =>
        Result(request, "failed", null, null, null, null, null, null, "RuntimeError: out of memory");

    // field names and shapes follow ModerationResult in the detox service
    private static string Result(SentModerationRequest request, string outcome, Guid? messageId, Guid? attemptId,
        int? version, object? probabilities, double? harmful, string? label, string? error) =>
        JsonSerializer.Serialize(new
        {
            schema = 1,
            message_id = messageId ?? Guid.NewGuid(),
            moderation_attempt_id = attemptId ?? request.Body.GetProperty("moderation_attempt_id").GetGuid(),
            comment_id = request.CommentId,
            comment_version = version ?? request.Body.GetProperty("comment_version").GetInt32(),
            outcome,
            probabilities,
            harmful,
            label,
            windows = probabilities is null ? (int?)null : 1,
            model_version = "toxicity-v1",
            scored_at = "2026-12-05T21:30:01.123456Z",
            processing_ms = 42,
            error,
            correlation_id = request.CorrelationId
        });
}
