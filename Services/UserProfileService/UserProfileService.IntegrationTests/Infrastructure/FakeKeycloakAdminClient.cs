using System.Collections.Concurrent;
using BLL.Exceptions;
using BLL.Keycloak;

namespace UserProfileService.IntegrationTests.Infrastructure;

public sealed class FakeKeycloakAdminClient : IKeycloakAdminClient
{
    private readonly ConcurrentDictionary<string, FakeUser> _users = new();

    public bool IsDown { get; set; }

    public bool RejectWrites { get; set; }

    public void AddUser(string userId, bool enabled = true) => _users[userId] = new FakeUser(enabled);

    public bool IsEnabled(string userId) => _users[userId].Enabled;

    public void SetEnabledDirectly(string userId, bool enabled) => _users[userId].Enabled = enabled;

    public void GrantRole(string userId, string role) => _users[userId].Roles.Add(role);

    public void RevokeRole(string userId, string role) => _users[userId].Roles.Remove(role);

    public Task<KeycloakUser?> FindUserAsync(string userId, CancellationToken cancellationToken)
    {
        ThrowIfDown();
        return Task.FromResult(_users.TryGetValue(userId, out var user) ? new KeycloakUser(user.Enabled) : null);
    }

    public Task<IReadOnlyCollection<string>> GetRealmRolesAsync(string userId, CancellationToken cancellationToken)
    {
        ThrowIfDown();
        return Task.FromResult<IReadOnlyCollection<string>>(Find(userId).Roles.ToArray());
    }

    public Task SetUserEnabledAsync(string userId, bool enabled, CancellationToken cancellationToken)
    {
        ThrowIfDown();
        if (RejectWrites)
            throw new KeycloakAdminException("Keycloak refused the update");

        Find(userId).Enabled = enabled;
        return Task.CompletedTask;
    }

    private void ThrowIfDown()
    {
        if (IsDown)
            throw new KeycloakAdminException("Keycloak is unreachable");
    }

    private FakeUser Find(string userId) =>
        _users.TryGetValue(userId, out var user)
            ? user
            : throw new NotFoundException($"User with id {userId} not found in Keycloak");

    private sealed class FakeUser(bool enabled)
    {
        public bool Enabled { get; set; } = enabled;
        public HashSet<string> Roles { get; } = [];
    }
}
