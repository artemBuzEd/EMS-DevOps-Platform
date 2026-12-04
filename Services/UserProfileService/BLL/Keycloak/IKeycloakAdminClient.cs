namespace BLL.Keycloak;

public interface IKeycloakAdminClient
{
    Task<KeycloakUser?> FindUserAsync(string userId, CancellationToken cancellationToken);
    Task<IReadOnlyCollection<string>> GetRealmRolesAsync(string userId, CancellationToken cancellationToken);
    Task SetUserEnabledAsync(string userId, bool enabled, CancellationToken cancellationToken);
}

public sealed record KeycloakUser(bool Enabled);
