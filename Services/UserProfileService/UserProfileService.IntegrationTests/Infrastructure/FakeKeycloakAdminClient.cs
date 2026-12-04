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

    public void GrantRole(string userId, string role) => _users[userId].DirectRoles.Add(role);

    public void RevokeRole(string userId, string role) => _users[userId].DirectRoles.Remove(role);

    public void GrantInheritedRole(string userId, string role) => _users[userId].InheritedRoles.Add(role);

    public bool HasDirectRole(string userId, string role) => _users[userId].DirectRoles.Contains(role);

    public Task<KeycloakUser?> FindUserAsync(string userId, CancellationToken cancellationToken)
    {
        ThrowIfDown();
        return Task.FromResult(_users.TryGetValue(userId, out var user) ? new KeycloakUser(user.Enabled) : null);
    }

    public Task<IReadOnlyCollection<string>> GetRealmRolesAsync(string userId, CancellationToken cancellationToken)
    {
        ThrowIfDown();
        var user = Find(userId);
        return Task.FromResult<IReadOnlyCollection<string>>(user.DirectRoles.Union(user.InheritedRoles).ToArray());
    }

    public Task SetUserEnabledAsync(string userId, bool enabled, CancellationToken cancellationToken)
    {
        ThrowIfDown();
        ThrowIfWriteRejected();

        Find(userId).Enabled = enabled;
        return Task.CompletedTask;
    }

    public Task GrantOrganizerAsync(string userId, CancellationToken cancellationToken)
        => SetOrganizerAsync(userId, true);

    public Task RevokeOrganizerAsync(string userId, CancellationToken cancellationToken)
        => SetOrganizerAsync(userId, false);

    private Task SetOrganizerAsync(string userId, bool grant)
    {
        ThrowIfDown();
        var user = Find(userId);
        if (user.DirectRoles.Contains(IKeycloakAdminClient.OrganizerRole) == grant)
            return Task.CompletedTask;

        ThrowIfWriteRejected();
        if (grant)
            user.DirectRoles.Add(IKeycloakAdminClient.OrganizerRole);
        else
            user.DirectRoles.Remove(IKeycloakAdminClient.OrganizerRole);
        return Task.CompletedTask;
    }

    private void ThrowIfWriteRejected()
    {
        if (RejectWrites)
            throw new KeycloakAdminException("Keycloak refused the update");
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
        public HashSet<string> DirectRoles { get; } = [];
        public HashSet<string> InheritedRoles { get; } = [];
    }
}
