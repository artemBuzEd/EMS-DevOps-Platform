namespace BLL.Keycloak;

public interface IKeycloakAdminClient
{
    const string OrganizerRole = "organizer";

    Task<KeycloakUser?> FindUserAsync(string userId, CancellationToken cancellationToken);
    Task<IReadOnlyCollection<string>> GetRealmRolesAsync(string userId, CancellationToken cancellationToken);
    Task SetUserEnabledAsync(string userId, bool enabled, CancellationToken cancellationToken);
    Task GrantOrganizerAsync(string userId, CancellationToken cancellationToken);
    Task RevokeOrganizerAsync(string userId, CancellationToken cancellationToken);
}

public sealed record KeycloakUser(bool Enabled);
