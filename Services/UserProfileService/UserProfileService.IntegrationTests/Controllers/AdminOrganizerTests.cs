using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DAL.Entities;
using DAL.EntityConfig;
using Microsoft.Extensions.DependencyInjection;
using UserProfileService.IntegrationTests.Infrastructure;

namespace UserProfileService.IntegrationTests.Controllers;

public class AdminOrganizerTests : IDisposable
{
    private const string Path = "/api/users/admin/users";
    private readonly CustomWebApplicationFactory _factory = new();
    private readonly HttpClient _client;

    public AdminOrganizerTests()
    {
        _factory.InitializeDb();
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<UserProfileDbContext>();
        foreach (var id in new[] { "alice", "profile-only" })
            db.UserProfiles.Add(new UserProfile
            {
                user_id = id, first_name = "Alice", last_name = "Smith", bio = "",
                birth_date = new DateTime(2000, 1, 1), created_at = new DateTime(2026, 3, 1)
            });
        db.SaveChanges();
        _factory.Keycloak.AddUser("alice");
        _client = _factory.CreateClient();
    }

    [Fact]
    public async Task GrantGivesTheUserOrganizerAccessAndCanBeRepeated()
    {
        using var first = await _client.PostAsync($"{Path}/alice/organizer/grant", null);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Contains("organizer", await _factory.Keycloak.GetRealmRolesAsync("alice", default));

        _factory.Keycloak.RejectWrites = true;
        using var repeat = await _client.PostAsync($"{Path}/alice/organizer/grant", null);
        Assert.Equal(HttpStatusCode.OK, repeat.StatusCode);
    }

    [Fact]
    public async Task GrantAddsADirectMappingEvenWhenOrganizerIsInherited()
    {
        _factory.Keycloak.GrantInheritedRole("alice", "organizer");

        using var response = await _client.PostAsync($"{Path}/alice/organizer/grant", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(_factory.Keycloak.HasDirectRole("alice", "organizer"));
    }

    [Fact]
    public async Task RevokeRemovesOnlyOrganizerAndCanBeRepeated()
    {
        _factory.Keycloak.GrantRole("alice", "organizer");
        _factory.Keycloak.GrantRole("alice", "user");

        using var first = await _client.PostAsync($"{Path}/alice/organizer/revoke", null);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(new[] { "user" }, await _factory.Keycloak.GetRealmRolesAsync("alice", default));

        _factory.Keycloak.RejectWrites = true;
        using var repeat = await _client.PostAsync($"{Path}/alice/organizer/revoke", null);
        Assert.Equal(HttpStatusCode.OK, repeat.StatusCode);
    }

    [Fact]
    public async Task AdminCannotRevokeTheirOwnOrganizerRole()
    {
        _factory.Keycloak.GrantRole("alice", "organizer");
        _client.DefaultRequestHeaders.Add("X-Test-Sub", "alice");

        using var response = await _client.PostAsync($"{Path}/alice/organizer/revoke", null);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("own", await DetailAsync(response));
        Assert.Contains("organizer", await _factory.Keycloak.GetRealmRolesAsync("alice", default));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RevokeReportsInheritedOrganizerAccessAndRemovesAnyDirectMapping(bool alsoDirect)
    {
        _factory.Keycloak.GrantInheritedRole("alice", "organizer");
        if (alsoDirect) _factory.Keycloak.GrantRole("alice", "organizer");

        using var response = await _client.PostAsync($"{Path}/alice/organizer/revoke", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("group or composite", await DetailAsync(response));
        Assert.False(_factory.Keycloak.HasDirectRole("alice", "organizer"));
        Assert.Contains("organizer", await _factory.Keycloak.GetRealmRolesAsync("alice", default));
    }

    [Theory]
    [InlineData("grant", false, HttpStatusCode.Unauthorized)]
    [InlineData("revoke", false, HttpStatusCode.Unauthorized)]
    [InlineData("grant", true, HttpStatusCode.Forbidden)]
    [InlineData("revoke", true, HttpStatusCode.Forbidden)]
    public async Task OnlyAnAdminCanChangeOrganizerAccess(string action, bool signedIn, HttpStatusCode status)
    {
        if (signedIn) _client.DefaultRequestHeaders.Add("X-Test-Roles", "organizer");
        else _client.DefaultRequestHeaders.Authorization = null;
        var hadOrganizer = action == "revoke";
        if (hadOrganizer) _factory.Keycloak.GrantRole("alice", "organizer");

        using var response = await _client.PostAsync($"{Path}/alice/organizer/{action}", null);

        Assert.Equal(status, response.StatusCode);
        Assert.Equal(hadOrganizer, _factory.Keycloak.HasDirectRole("alice", "organizer"));
    }

    [Theory]
    [InlineData("grant", "profile-only")]
    [InlineData("revoke", "profile-only")]
    [InlineData("grant", "keycloak-only")]
    [InlineData("revoke", "keycloak-only")]
    public async Task BothTheProfileAndTheKeycloakUserMustExist(string action, string target)
    {
        _factory.Keycloak.AddUser("keycloak-only");
        var hadOrganizer = action == "revoke";
        if (hadOrganizer) _factory.Keycloak.GrantRole("keycloak-only", "organizer");

        using var response = await _client.PostAsync($"{Path}/{target}/organizer/{action}", null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains(target, await DetailAsync(response));
        Assert.Equal(hadOrganizer, _factory.Keycloak.HasDirectRole("keycloak-only", "organizer"));
    }

    [Theory]
    [InlineData("grant", true)]
    [InlineData("revoke", true)]
    [InlineData("grant", false)]
    [InlineData("revoke", false)]
    public async Task KeycloakFailuresReturnBadGatewayWithTheReason(string action, bool down)
    {
        var hadOrganizer = action == "revoke";
        if (hadOrganizer) _factory.Keycloak.GrantRole("alice", "organizer");
        _factory.Keycloak.IsDown = down;
        _factory.Keycloak.RejectWrites = !down;

        using var response = await _client.PostAsync($"{Path}/alice/organizer/{action}", null);

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Equal(down ? "Keycloak is unreachable" : "Keycloak refused the update", await DetailAsync(response));
        Assert.Equal(hadOrganizer, _factory.Keycloak.HasDirectRole("alice", "organizer"));
    }

    [Fact]
    public async Task GrantIsAllowedWhileTheUserIsSuspended()
    {
        using var suspension = await _client.PostAsJsonAsync($"{Path}/alice/suspend", new { reason = "testing" });
        suspension.EnsureSuccessStatusCode();

        using var response = await _client.PostAsync($"{Path}/alice/organizer/grant", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var profile = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(profile.GetProperty("isSuspended").GetBoolean());
        Assert.False(_factory.Keycloak.IsEnabled("alice"));
        Assert.True(_factory.Keycloak.HasDirectRole("alice", "organizer"));
    }

    [Theory]
    [InlineData("grant")]
    [InlineData("revoke")]
    public async Task CallersCannotChooseARoleThroughTheRouteQueryOrBody(string action)
    {
        var revoke = action == "revoke";
        if (revoke)
        {
            _factory.Keycloak.GrantRole("alice", "admin");
            _factory.Keycloak.GrantRole("alice", "organizer");
        }

        using var otherRoute = await _client.PostAsync($"{Path}/alice/admin/{action}", null);
        Assert.Equal(HttpStatusCode.NotFound, otherRoute.StatusCode);
        using var response = await _client.PostAsJsonAsync($"{Path}/alice/organizer/{action}?role=admin", new { role = "admin" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(revoke, _factory.Keycloak.HasDirectRole("alice", "admin"));
        Assert.Equal(!revoke, _factory.Keycloak.HasDirectRole("alice", "organizer"));
    }

    [Theory]
    [InlineData("grant", "GrantOrganizer")]
    [InlineData("revoke", "RevokeOrganizer")]
    public async Task TheAuditLogIdentifiesTheActionCallerAndTarget(string action, string loggedAction)
    {
        _client.DefaultRequestHeaders.Add("X-Test-Sub", "second-admin");
        using var response = await _client.PostAsync($"{Path}/alice/organizer/{action}", null);
        response.EnsureSuccessStatusCode();

        var entry = Assert.Single(_factory.AdminUserLogs.Entries);
        Assert.Equal(loggedAction, entry.Properties["Action"]);
        Assert.Equal("second-admin", entry.Properties["AdminId"]);
        Assert.Equal("alice", entry.Properties["TargetUserId"]);
    }

    private static async Task<string?> DetailAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString();

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }
}
