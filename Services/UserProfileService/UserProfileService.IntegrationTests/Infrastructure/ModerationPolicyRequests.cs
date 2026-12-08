using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;

namespace UserProfileService.IntegrationTests.Infrastructure;

public static class ModerationPolicyRequests
{
    public const string PolicyUrl = "/api/users/admin/moderation-policy";

    public static async Task<JsonElement> GetPolicyAsync(this HttpClient client)
    {
        using var request = AsAdmin(HttpMethod.Get, PolicyUrl);
        using var response = await client.SendAsync(request);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    // fields left out keep their current value
    public static async Task<JsonElement> ChangePolicyAsync(this HttpClient client, string? mode = null,
        decimal? review = null, decimal? reject = null, decimal? hateReview = null, bool? autoReject = null,
        string reason = "test change")
    {
        var current = await client.GetPolicyAsync();
        using var request = AsAdmin(HttpMethod.Put, PolicyUrl);
        request.Content = JsonContent.Create(new
        {
            mode = mode ?? current.GetProperty("mode").GetString(),
            reviewThreshold = review ?? current.GetProperty("reviewThreshold").GetDecimal(),
            rejectThreshold = reject ?? current.GetProperty("rejectThreshold").GetDecimal(),
            hateReviewThreshold = hateReview ?? current.GetProperty("hateReviewThreshold").GetDecimal(),
            autoRejectEnabled = autoReject ?? current.GetProperty("autoRejectEnabled").GetBoolean(),
            version = current.GetProperty("version").GetInt32(),
            reason
        });
        using var response = await client.SendAsync(request);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static HttpRequestMessage AsAdmin(HttpMethod method, string url)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new(TestAuthHandler.SchemeName);
        request.Headers.Add("X-Test-Roles", "admin");
        return request;
    }
}
