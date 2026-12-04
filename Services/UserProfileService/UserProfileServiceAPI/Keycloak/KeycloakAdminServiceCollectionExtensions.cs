using BLL.Keycloak;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace WebApplication1.Keycloak;

public static class KeycloakAdminServiceCollectionExtensions
{
    public static IServiceCollection AddKeycloakAdminClient(
        this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<KeycloakAdminOptions>(configuration.GetSection("Keycloak"));
        services.AddHttpClient(KeycloakAdminClient.HttpClientName);
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IKeycloakAdminClient, KeycloakAdminClient>();
        return services;
    }
}
