using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using DAL.Entities;
using DAL.EntityConfig;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using UserProfileService.IntegrationTests.Infrastructure;

namespace UserProfileService.IntegrationTests.Controllers;

public class AdminUserSuspensionTests : IDisposable
{
    private const string Path = "/api/users/admin/users";
    private readonly CustomWebApplicationFactory _factory = new();
    private readonly HttpClient _client;

    public AdminUserSuspensionTests()
    {
        _factory.InitializeDb();
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<UserProfileDbContext>();
        db.UserProfiles.AddRange(
            Profile(TestAuthHandler.DefaultSub, "Test", "User"),
            Profile("alice", "Alice", "Smith"),
            Profile("bob", "Bob", "Jones"),
            Profile("carol", "Carol", "White"));
        db.SaveChanges();
        _factory.Keycloak.AddUser("alice");
        _factory.Keycloak.AddUser("bob");
        _client = _factory.CreateClient();
    }

    [Fact]
    public async Task SuspendedUserIsMarkedSuspendedInTheList()
    {
        using var response = await Suspend("alice", "spam");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        Assert.Equal(new[] { "alice" }, SuspendedIds(await ListAsync()));
    }

    [Fact]
    public async Task SuspendedUserIsDisabledInKeycloak()
    {
        using var response = await Suspend("alice", "spam");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        Assert.False(_factory.Keycloak.IsEnabled("alice"));
    }

    [Theory]
    [InlineData("suspend", false, HttpStatusCode.Unauthorized)]
    [InlineData("suspend", true, HttpStatusCode.Forbidden)]
    [InlineData("unsuspend", false, HttpStatusCode.Unauthorized)]
    [InlineData("unsuspend", true, HttpStatusCode.Forbidden)]
    [InlineData("resync", false, HttpStatusCode.Unauthorized)]
    [InlineData("resync", true, HttpStatusCode.Forbidden)]
    public async Task EveryActionRequiresAnAdmin(string action, bool signedIn, HttpStatusCode expected)
    {
        // keycloak says disabled and the profile says not suspended so each action would change something
        _factory.Keycloak.SetEnabledDirectly("alice", false);
        using var caller = _factory.CreateClient();
        if (signedIn) caller.DefaultRequestHeaders.Add("X-Test-Roles", "organizer");
        else caller.DefaultRequestHeaders.Authorization = null;

        using var response = await caller.PostAsJsonAsync($"{Path}/alice/{action}", new { reason = "spam" });

        Assert.Equal(expected, response.StatusCode);
        Assert.False(_factory.Keycloak.IsEnabled("alice"));
        Assert.Empty(SuspendedIds(await ListAsync()));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"reason":null}""")]
    [InlineData("""{"reason":""}""")]
    [InlineData("""{"reason":"   "}""")]
    public async Task SuspendNeedsAReasonAndChangesNothingWithout(string body)
    {
        using var content = new StringContent(body, Encoding.UTF8, "application/json");

        using var response = await _client.PostAsync($"{Path}/alice/suspend", content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True(_factory.Keycloak.IsEnabled("alice"));
        Assert.Empty(SuspendedIds(await ListAsync()));
    }

    [Fact]
    public async Task SuspendWithoutABodyNeedsAReason()
    {
        using var response = await _client.PostAsync($"{Path}/alice/suspend", null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task SuspendingSomeoneWithoutAProfileIsNotFoundAndLeavesKeycloakAlone()
    {
        _factory.Keycloak.AddUser("ghost");

        using var response = await Suspend("ghost", "spam");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.True(_factory.Keycloak.IsEnabled("ghost"));
    }

    [Fact]
    public async Task SuspendingSomeoneKeycloakDoesNotKnowIsNotFoundAndChangesNothing()
    {
        using var response = await Suspend("carol", "spam");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(SuspendedIds(await ListAsync()));
    }

    [Fact]
    public async Task AdminCannotSuspendThemselves()
    {
        _factory.Keycloak.AddUser(TestAuthHandler.DefaultSub);

        using var response = await Suspend(TestAuthHandler.DefaultSub, "testing");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.False(string.IsNullOrWhiteSpace(await DetailAsync(response)));
        Assert.True(_factory.Keycloak.IsEnabled(TestAuthHandler.DefaultSub));
    }

    [Fact]
    public async Task AdminsCannotBeSuspended()
    {
        _factory.Keycloak.GrantRole("bob", "admin");

        using var response = await Suspend("bob", "spam");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.False(string.IsNullOrWhiteSpace(await DetailAsync(response)));
        Assert.True(_factory.Keycloak.IsEnabled("bob"));
        Assert.Empty(SuspendedIds(await ListAsync()));
    }

    [Fact]
    public async Task SuspendingTwiceIsHarmless()
    {
        using var first = await Suspend("alice", "spam");

        using var second = await Suspend("alice", "still spam");

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(new[] { "alice" }, SuspendedIds(await ListAsync()));
        Assert.False(_factory.Keycloak.IsEnabled("alice"));
    }

    [Fact]
    public async Task KeycloakBeingDownLeavesTheDatabaseUnchanged()
    {
        _factory.Keycloak.IsDown = true;

        using var response = await Suspend("alice", "spam");
        _factory.Keycloak.IsDown = false;

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.False(string.IsNullOrWhiteSpace(await DetailAsync(response)));
        Assert.Empty(SuspendedIds(await ListAsync()));
    }

    [Fact]
    public async Task KeycloakRefusingTheUpdateLeavesTheDatabaseUnchanged()
    {
        _factory.Keycloak.RejectWrites = true;

        using var response = await Suspend("alice", "spam");

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Empty(SuspendedIds(await ListAsync()));
        Assert.True(_factory.Keycloak.IsEnabled("alice"));
    }

    [Fact]
    public async Task DatabaseFailureAfterTheKeycloakUpdateIsAnErrorThatLeavesKeycloakUpdated()
    {
        _factory.ProfileWrites.FailNext();

        using var response = await Suspend("alice", "spam");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var detail = await DetailAsync(response);
        Assert.Contains("Keycloak", detail);
        Assert.DoesNotContain("simulated database failure", detail);
        Assert.False(_factory.Keycloak.IsEnabled("alice"));
        Assert.Empty(SuspendedIds(await ListAsync()));
    }

    [Fact]
    public async Task RetryingAfterADatabaseFailureSucceeds()
    {
        _factory.ProfileWrites.FailNext();
        using var failed = await Suspend("alice", "spam");

        using var retried = await Suspend("alice", "spam");

        Assert.Equal(HttpStatusCode.OK, retried.StatusCode);
        Assert.Equal(new[] { "alice" }, SuspendedIds(await ListAsync()));
    }

    [Fact]
    public async Task TheAdminRoleIsReadFromKeycloakAtCallTime()
    {
        _factory.Keycloak.GrantRole("bob", "admin");
        using var whileAdmin = await Suspend("bob", "spam");
        _factory.Keycloak.RevokeRole("bob", "admin");

        using var afterwards = await Suspend("bob", "spam");

        Assert.Equal(HttpStatusCode.Forbidden, whileAdmin.StatusCode);
        Assert.Equal(HttpStatusCode.OK, afterwards.StatusCode);
    }

    [Fact]
    public async Task UnsuspendingRestoresTheUserInKeycloakAndTheList()
    {
        using var suspended = await Suspend("alice", "spam");

        using var response = await Unsuspend("alice");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(_factory.Keycloak.IsEnabled("alice"));
        Assert.Empty(SuspendedIds(await ListAsync()));
    }

    [Fact]
    public async Task UnsuspendingSomeoneWithoutAProfileIsNotFound()
    {
        _factory.Keycloak.AddUser("ghost", enabled: false);

        using var response = await Unsuspend("ghost");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.False(_factory.Keycloak.IsEnabled("ghost"));
    }

    [Fact]
    public async Task UnsuspendingSomeoneKeycloakDoesNotKnowIsNotFound()
    {
        using var response = await Unsuspend("carol");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task UnsuspendingAUserWhoIsNotSuspendedIsHarmless()
    {
        using var response = await Unsuspend("alice");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(_factory.Keycloak.IsEnabled("alice"));
        Assert.Empty(SuspendedIds(await ListAsync()));
    }

    [Fact]
    public async Task UnsuspendingTwiceIsHarmless()
    {
        using var suspended = await Suspend("alice", "spam");
        using var first = await Unsuspend("alice");

        using var second = await Unsuspend("alice");

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.True(_factory.Keycloak.IsEnabled("alice"));
        Assert.Empty(SuspendedIds(await ListAsync()));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task KeycloakFailingWhileUnsuspendingLeavesTheUserSuspended(bool keycloakDown)
    {
        using var suspended = await Suspend("alice", "spam");
        _factory.Keycloak.IsDown = keycloakDown;
        _factory.Keycloak.RejectWrites = !keycloakDown;

        using var response = await Unsuspend("alice");
        _factory.Keycloak.IsDown = false;

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Equal(new[] { "alice" }, SuspendedIds(await ListAsync()));
        Assert.False(_factory.Keycloak.IsEnabled("alice"));
    }

    [Fact]
    public async Task DatabaseFailureWhileUnsuspendingLeavesKeycloakUpdatedAndARetrySucceeds()
    {
        using var suspended = await Suspend("alice", "spam");
        _factory.ProfileWrites.FailNext();

        using var failed = await Unsuspend("alice");

        Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        Assert.Contains("Keycloak", await DetailAsync(failed));
        Assert.True(_factory.Keycloak.IsEnabled("alice"));
        Assert.Equal(new[] { "alice" }, SuspendedIds(await ListAsync()));

        using var retried = await Unsuspend("alice");

        Assert.Equal(HttpStatusCode.OK, retried.StatusCode);
        Assert.Empty(SuspendedIds(await ListAsync()));
    }

    [Fact]
    public async Task ResyncMarksTheUserSuspendedWhenKeycloakHasThemDisabled()
    {
        _factory.Keycloak.SetEnabledDirectly("alice", false);

        using var response = await Resync("alice");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new[] { "alice" }, SuspendedIds(await ListAsync()));
        Assert.False(_factory.Keycloak.IsEnabled("alice"));
    }

    [Fact]
    public async Task ResyncClearsTheSuspensionWhenKeycloakHasTheUserEnabled()
    {
        using var suspended = await Suspend("alice", "spam");
        _factory.Keycloak.SetEnabledDirectly("alice", true);

        using var response = await Resync("alice");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(SuspendedIds(await ListAsync()));
        Assert.True(_factory.Keycloak.IsEnabled("alice"));
    }

    [Fact]
    public async Task ResyncWhenAlreadyInSyncChangesNothing()
    {
        using var suspended = await Suspend("alice", "spam");

        using var response = await Resync("alice");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new[] { "alice" }, SuspendedIds(await ListAsync()));
        Assert.False(_factory.Keycloak.IsEnabled("alice"));
    }

    [Fact]
    public async Task ResyncRepairsASuspensionWhoseDatabaseWriteFailed()
    {
        _factory.ProfileWrites.FailNext();
        using var failed = await Suspend("alice", "spam");

        using var response = await Resync("alice");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new[] { "alice" }, SuspendedIds(await ListAsync()));
    }

    [Fact]
    public async Task ResyncOfSomeoneWithoutAProfileIsNotFound()
    {
        _factory.Keycloak.AddUser("ghost");

        using var response = await Resync("ghost");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task ResyncOfSomeoneKeycloakDoesNotKnowIsNotFound()
    {
        using var response = await Resync("carol");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task ResyncWithKeycloakDownLeavesTheDatabaseUnchanged()
    {
        _factory.Keycloak.SetEnabledDirectly("alice", false);
        _factory.Keycloak.IsDown = true;

        using var response = await Resync("alice");
        _factory.Keycloak.IsDown = false;

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Empty(SuspendedIds(await ListAsync()));
    }

    [Fact]
    public async Task ResyncFailingToSaveIsAnErrorThatHidesTheDatabaseText()
    {
        _factory.Keycloak.SetEnabledDirectly("alice", false);
        _factory.ProfileWrites.FailNext();

        using var failed = await Resync("alice");

        Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        Assert.DoesNotContain("simulated database failure", await DetailAsync(failed));
        Assert.Empty(SuspendedIds(await ListAsync()));

        using var retried = await Resync("alice");

        Assert.Equal(HttpStatusCode.OK, retried.StatusCode);
        Assert.Equal(new[] { "alice" }, SuspendedIds(await ListAsync()));
    }

    [Fact]
    public async Task ListCanBeFilteredToSuspendedUsers()
    {
        using var first = await Suspend("alice", "spam");
        using var second = await Suspend("bob", "spam");

        var page = await ListAsync("suspended=true");

        Assert.Equal(new[] { "alice", "bob" }, ListedIds(page));
        Assert.Equal(2, page.GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task ListCanBeFilteredToUsersWhoAreNotSuspended()
    {
        using var suspended = await Suspend("alice", "spam");

        var page = await ListAsync("suspended=false");

        Assert.Equal(new[] { "bob", "carol", TestAuthHandler.DefaultSub }, ListedIds(page));
        Assert.Equal(3, page.GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task ListWithoutTheFilterShowsEveryone()
    {
        using var suspended = await Suspend("alice", "spam");

        var page = await ListAsync();

        Assert.Equal(new[] { "alice", "bob", "carol", TestAuthHandler.DefaultSub }, ListedIds(page));
    }

    [Fact]
    public async Task SuspendedFilterCombinesWithSearch()
    {
        using var suspended = await Suspend("alice", "spam");

        var page = await ListAsync("suspended=false&search=alice");

        Assert.Empty(ListedIds(page));
    }

    [Fact]
    public async Task SuspendedFilterRejectsValuesThatAreNotBooleans()
    {
        using var response = await _client.GetAsync($"{Path}?suspended=maybe");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task EachActionWritesOneStructuredLogEntry()
    {
        using var suspended = await Suspend("alice", "spam");
        using var unsuspended = await Unsuspend("alice");
        using var resynced = await Resync("alice");

        var entries = _factory.AdminUserLogs.Entries;

        Assert.Equal(3, entries.Count);
        AssertLogged(entries.ElementAt(0), LogLevel.Information, "Suspend", "alice", "spam");
        AssertLogged(entries.ElementAt(1), LogLevel.Information, "Unsuspend", "alice", null);
        AssertLogged(entries.ElementAt(2), LogLevel.Information, "Resync", "alice", null);
    }

    [Fact]
    public async Task ADatabaseFailureAfterTheKeycloakUpdateIsLoggedAsAnError()
    {
        _factory.ProfileWrites.FailNext();

        using var response = await Suspend("alice", "spam");

        var entry = Assert.Single(_factory.AdminUserLogs.Entries);
        AssertLogged(entry, LogLevel.Error, "Suspend", "alice", "spam");
        Assert.NotNull(entry.Exception);
    }

    [Fact]
    public async Task RejectedRequestsWriteNoLogEntry()
    {
        using var forbidden = await Suspend(TestAuthHandler.DefaultSub, "testing");
        using var missing = await Suspend("nobody", "spam");
        using var noReason = await Suspend("alice", " ");

        Assert.Empty(_factory.AdminUserLogs.Entries);
    }

    private static void AssertLogged(CapturedLog entry, LogLevel level, string action, string target, string? reason)
    {
        Assert.Equal(level, entry.Level);
        Assert.Equal(action, entry.Properties["Action"]);
        Assert.Equal(TestAuthHandler.DefaultSub, entry.Properties["AdminId"]);
        Assert.Equal(target, entry.Properties["TargetUserId"]);
        Assert.Equal(reason, entry.Properties["Reason"]);
    }

    private Task<HttpResponseMessage> Suspend(string userId, string? reason) =>
        _client.PostAsJsonAsync($"{Path}/{userId}/suspend", new { reason });

    private Task<HttpResponseMessage> Unsuspend(string userId) =>
        _client.PostAsync($"{Path}/{userId}/unsuspend", null);

    private Task<HttpResponseMessage> Resync(string userId) =>
        _client.PostAsync($"{Path}/{userId}/resync", null);

    private async Task<JsonElement> ListAsync(string query = "") =>
        await _client.GetFromJsonAsync<JsonElement>($"{Path}?{query}");

    private static async Task<string?> DetailAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString();

    private static string?[] ListedIds(JsonElement page) => page.GetProperty("items").EnumerateArray()
        .Select(item => item.GetProperty("userId").GetString())
        .ToArray();

    private static string?[] SuspendedIds(JsonElement page) => page.GetProperty("items").EnumerateArray()
        .Where(item => item.GetProperty("isSuspended").GetBoolean())
        .Select(item => item.GetProperty("userId").GetString())
        .ToArray();

    private static UserProfile Profile(string id, string first, string last) => new()
    {
        user_id = id, first_name = first, last_name = last, bio = "", birth_date = new DateTime(2000, 1, 1),
        created_at = new DateTime(2026, 3, 1)
    };

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }
}
