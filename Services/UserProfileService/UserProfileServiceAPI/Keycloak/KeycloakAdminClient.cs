using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using BLL.Exceptions;
using BLL.Keycloak;
using Microsoft.Extensions.Options;

namespace WebApplication1.Keycloak;

public sealed class KeycloakAdminClient(
    IHttpClientFactory httpClients,
    IOptions<KeycloakAdminOptions> options,
    TimeProvider time,
    ILogger<KeycloakAdminClient> logger) : IKeycloakAdminClient
{
    public const string HttpClientName = "keycloak-admin";

    private const string ClientId = "ems-admin";
    private const string RealmsSegment = "/realms/";
    private static readonly TimeSpan TokenSkew = TimeSpan.FromSeconds(30);

    private readonly SemaphoreSlim _tokenLock = new(1, 1);
    private volatile CachedToken? _cached;

    public async Task<KeycloakUser?> FindUserAsync(string userId, CancellationToken cancellationToken)
    {
        var user = await GetUserAsync(userId, cancellationToken);
        return user is null ? null : new KeycloakUser(IsEnabled(user));
    }

    public async Task<IReadOnlyCollection<string>> GetRealmRolesAsync(
        string userId, CancellationToken cancellationToken)
    {
        var roles = await ReadRealmMappingsAsync(userId, "/composite", cancellationToken);
        return roles
            .Select(role => role?["name"]?.GetValue<string>())
            .OfType<string>()
            .ToArray();
    }

    public async Task GrantOrganizerAsync(string userId, CancellationToken cancellationToken)
    {
        var available = await ReadRealmMappingsAsync(userId, "/available", cancellationToken);
        if (FindOrganizer(available) is { } role)
        {
            await WriteRealmMappingAsync(userId, HttpMethod.Post, role, cancellationToken);
            return;
        }

        var direct = await ReadRealmMappingsAsync(userId, "", cancellationToken);
        if (FindOrganizer(direct) is null)
            throw new KeycloakAdminException("Keycloak did not make the organizer role available to grant.");
    }

    public async Task RevokeOrganizerAsync(string userId, CancellationToken cancellationToken)
    {
        var direct = await ReadRealmMappingsAsync(userId, "", cancellationToken);
        if (FindOrganizer(direct) is { } role)
            await WriteRealmMappingAsync(userId, HttpMethod.Delete, role, cancellationToken);
    }

    private static JsonNode? FindOrganizer(JsonArray roles) =>
        roles.FirstOrDefault(role => role?["name"]?.GetValue<string>() == IKeycloakAdminClient.OrganizerRole);

    private async Task<JsonArray> ReadRealmMappingsAsync(string userId, string suffix, CancellationToken cancellationToken)
    {
        var path = $"{UserPath(userId)}/role-mappings/realm{suffix}";
        using var response = await SendAuthorizedAsync(HttpMethod.Get, path, null, cancellationToken);
        EnsureUserRequestSucceeded(response, userId);
        return await ReadAsync<JsonArray>(response, cancellationToken);
    }

    private async Task WriteRealmMappingAsync(
        string userId, HttpMethod method, JsonNode role, CancellationToken cancellationToken)
    {
        var path = $"{UserPath(userId)}/role-mappings/realm";
        using var response = await SendAuthorizedAsync(method, path, new JsonArray(role.DeepClone()), cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            if (await GetUserAsync(userId, cancellationToken) is null)
                throw UserNotFound(userId);

            throw new KeycloakAdminException("Keycloak could not find the organizer role during the update. Retry the action.");
        }
        EnsureSuccess(response);
    }

    public async Task SetUserEnabledAsync(string userId, bool enabled, CancellationToken cancellationToken)
    {
        // fields left out of a put can be cleared so read the user first and send it all back
        var user = await GetUserAsync(userId, cancellationToken) ?? throw UserNotFound(userId);
        if (IsEnabled(user) == enabled)
            return;

        user["enabled"] = enabled;
        using var write = await SendAuthorizedAsync(HttpMethod.Put, UserPath(userId), user, cancellationToken);
        EnsureUserRequestSucceeded(write, userId);
    }

    private async Task<JsonObject?> GetUserAsync(string userId, CancellationToken cancellationToken)
    {
        using var response = await SendAuthorizedAsync(HttpMethod.Get, UserPath(userId), null, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;

        EnsureSuccess(response);
        return await ReadAsync<JsonObject>(response, cancellationToken);
    }

    private async Task<HttpResponseMessage> SendAuthorizedAsync(
        HttpMethod method, string path, JsonNode? body, CancellationToken cancellationToken)
    {
        var url = $"{AdminBaseUrl()}/{path}";
        for (var attempt = 0; ; attempt++)
        {
            var token = await GetTokenAsync(cancellationToken);
            using var request = new HttpRequestMessage(method, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (body is not null)
                request.Content = JsonContent.Create(body);

            var response = await SendAsync(request, cancellationToken);
            if (response.StatusCode != HttpStatusCode.Unauthorized || attempt > 0)
                return response;

            // token was revoked or keys rotated so get a fresh one and try once more
            response.Dispose();
            if (_cached?.Value == token)
                _cached = null;
        }
    }

    private async Task<string> GetTokenAsync(CancellationToken cancellationToken)
    {
        if (FreshToken() is { } cached)
            return cached;

        await _tokenLock.WaitAsync(cancellationToken);
        try
        {
            if (FreshToken() is { } refreshed)
                return refreshed;

            return await RequestTokenAsync(cancellationToken);
        }
        finally
        {
            _tokenLock.Release();
        }
    }

    private string? FreshToken() =>
        _cached is { } token && token.ExpiresAt > time.GetUtcNow() ? token.Value : null;

    private async Task<string> RequestTokenAsync(CancellationToken cancellationToken)
    {
        var secret = options.Value.AdminClientSecret;
        if (string.IsNullOrWhiteSpace(secret))
            throw new InvalidOperationException(
                "The Keycloak admin client secret is not configured. Set Keycloak:AdminClientSecret");

        using var request = new HttpRequestMessage(HttpMethod.Post, $"{Authority()}/protocol/openid-connect/token")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = ClientId,
                ["client_secret"] = secret
            })
        };

        using var response = await SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            logger.LogError("Keycloak refused the {ClientId} client credentials with status {StatusCode}",
                ClientId, (int)response.StatusCode);
            throw new KeycloakAdminException(
                $"Keycloak refused the {ClientId} client credentials ({(int)response.StatusCode}). Check the client secret");
        }

        var body = await ReadAsync<JsonObject>(response, cancellationToken);
        var accessToken = body["access_token"]?.GetValue<string>()
            ?? throw new KeycloakAdminException("Keycloak returned no access token");
        var lifetime = TimeSpan.FromSeconds(body["expires_in"]?.GetValue<int>() ?? 0);

        _cached = new CachedToken(accessToken, time.GetUtcNow() + lifetime - TokenSkew);
        return accessToken;
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            return await httpClients.CreateClient(HttpClientName).SendAsync(request, cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(ex, "Keycloak request to {Url} failed", request.RequestUri);
            throw new KeycloakAdminException("Keycloak could not be reached", ex);
        }
    }

    private void EnsureUserRequestSucceeded(HttpResponseMessage response, string userId)
    {
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw UserNotFound(userId);

        EnsureSuccess(response);
    }

    private void EnsureSuccess(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode)
            return;

        var status = (int)response.StatusCode;
        logger.LogError("Keycloak admin API returned {StatusCode} for {Method} {Url}",
            status, response.RequestMessage?.Method, response.RequestMessage?.RequestUri);

        throw new KeycloakAdminException(response.StatusCode == HttpStatusCode.Forbidden
            ? "Keycloak refused the request (403). The admin client needs the realm-management roles view-users and manage-users"
            : $"Keycloak returned {status}");
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken)
        where T : JsonNode
    {
        try
        {
            return await response.Content.ReadFromJsonAsync<T>(cancellationToken)
                ?? throw new KeycloakAdminException("Keycloak returned an empty response");
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            throw new KeycloakAdminException("Keycloak returned a response that could not be read", ex);
        }
    }

    private static bool IsEnabled(JsonObject user) =>
        user["enabled"] is JsonValue value && value.TryGetValue<bool>(out var enabled) && enabled;

    private static string UserPath(string userId) => $"users/{Uri.EscapeDataString(userId)}";

    private static NotFoundException UserNotFound(string userId) =>
        new($"User with id {userId} not found in Keycloak");

    private string Authority()
    {
        var authority = options.Value.Authority.TrimEnd('/');
        if (authority.Length == 0)
            throw new InvalidOperationException("The Keycloak authority is not configured. Set Keycloak:Authority");

        return authority;
    }

    // admin api sits under admin realms with the same realm name as the authority
    private string AdminBaseUrl()
    {
        var authority = Authority();
        var marker = authority.LastIndexOf(RealmsSegment, StringComparison.Ordinal);
        if (marker < 0)
            throw new InvalidOperationException(
                "Keycloak:Authority must end with realms and the realm name to find the admin api");

        return $"{authority[..marker]}/admin{RealmsSegment}{authority[(marker + RealmsSegment.Length)..]}";
    }

    private sealed record CachedToken(string Value, DateTimeOffset ExpiresAt);
}
