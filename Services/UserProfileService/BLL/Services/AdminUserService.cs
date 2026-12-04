using BLL.DTOs.Responce;
using BLL.Exceptions;
using BLL.Keycloak;
using BLL.Services.Contracts;
using DAL.Entities;
using DAL.UoW;
using FluentValidation;
using Microsoft.Extensions.Logging;

namespace BLL.Services;

public class AdminUserService(
    IUnitOfWork unitOfWork,
    IKeycloakAdminClient keycloak,
    ILogger<AdminUserService> logger) : IAdminUserService
{
    private const string AdminRole = "admin";

    private const string PerformedTemplate =
        "Admin {AdminId} performed {Action} on user {TargetUserId} with reason {Reason}";

    private const string SaveFailedTemplate =
        "Admin {AdminId} could not save {Action} on user {TargetUserId} with reason {Reason}";

    private const string KeycloakUpdatedMessage =
        "Keycloak was updated but saving the change failed. Retry the action or use Resync";

    private const string ResyncFailedMessage = "Saving the change failed. Use Resync to try again";

    public async Task<AdminUserResponse> SuspendAsync(
        string adminId, string userId, string? reason, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(reason))
            throw new ValidationException("A reason is required to suspend a user.");

        if (string.Equals(userId, adminId, StringComparison.OrdinalIgnoreCase))
            throw new ForbiddenException("You can't suspend yourself.");

        var (profile, _) = await LoadAsync(userId, cancellationToken);

        if ((await keycloak.GetRealmRolesAsync(userId, cancellationToken)).Contains(AdminRole))
            throw new ForbiddenException("Admins can't be suspended.");

        var action = new AdminAction(adminId, "Suspend", userId, reason);
        return await ChangeAccessAsync(action, profile, true, cancellationToken);
    }

    public async Task<AdminUserResponse> UnsuspendAsync(
        string adminId, string userId, CancellationToken cancellationToken)
    {
        var (profile, _) = await LoadAsync(userId, cancellationToken);

        var action = new AdminAction(adminId, "Unsuspend", userId, null);
        return await ChangeAccessAsync(action, profile, false, cancellationToken);
    }

    public async Task<AdminUserResponse> ResyncAsync(
        string adminId, string userId, CancellationToken cancellationToken)
    {
        var (profile, keycloakUser) = await LoadAsync(userId, cancellationToken);

        var action = new AdminAction(adminId, "Resync", userId, null);
        return await SaveSuspendedAsync(action, profile, !keycloakUser.Enabled, ResyncFailedMessage, cancellationToken);
    }

    public async Task<AdminUserResponse> SetOrganizerAsync(
        string adminId, string userId, bool grant, CancellationToken cancellationToken)
    {
        logger.LogInformation("Admin {AdminId} requested {Action} on user {TargetUserId}",
            adminId, grant ? "GrantOrganizer" : "RevokeOrganizer", userId);
        if (!grant && string.Equals(userId, adminId, StringComparison.OrdinalIgnoreCase))
            throw new ForbiddenException("You can't revoke your own organizer role.");

        var profile = await GetProfileAsync(userId);
        if (grant)
            await keycloak.GrantOrganizerAsync(userId, cancellationToken);
        else
        {
            await keycloak.RevokeOrganizerAsync(userId, cancellationToken);
            var effectiveRoles = await keycloak.GetRealmRolesAsync(userId, cancellationToken);
            if (effectiveRoles.Contains(IKeycloakAdminClient.OrganizerRole))
                throw new ConflictException("This user still has organizer access. A group or composite role may be granting it.");
        }

        return AdminUserResponse.From(profile);
    }

    private async Task<UserProfile> GetProfileAsync(string userId) =>
        await unitOfWork.UserProfileRepository.GetByIdAsync(userId) ?? throw ProfileNotFound(userId);

    private async Task<(UserProfile Profile, KeycloakUser KeycloakUser)> LoadAsync(
        string userId, CancellationToken cancellationToken)
    {
        var profile = await GetProfileAsync(userId);

        var keycloakUser = await keycloak.FindUserAsync(userId, cancellationToken)
            ?? throw new NotFoundException($"User with id {userId} not found in Keycloak");

        return (profile, keycloakUser);
    }

    private async Task<AdminUserResponse> ChangeAccessAsync(
        AdminAction action, UserProfile profile, bool suspended, CancellationToken cancellationToken)
    {
        await keycloak.SetUserEnabledAsync(action.UserId, !suspended, cancellationToken);
        return await SaveSuspendedAsync(action, profile, suspended, KeycloakUpdatedMessage, cancellationToken);
    }

    private async Task<AdminUserResponse> SaveSuspendedAsync(
        AdminAction action, UserProfile profile, bool suspended, string failureMessage,
        CancellationToken cancellationToken)
    {
        bool updated;
        try
        {
            updated = await unitOfWork.UserProfileRepository.SetSuspendedAsync(
                action.UserId, suspended, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, SaveFailedTemplate, action.AdminId, action.Name, action.UserId, action.Reason);
            throw new ApplicationException(failureMessage, ex);
        }

        if (!updated)
            throw ProfileNotFound(action.UserId);

        logger.LogInformation(PerformedTemplate, action.AdminId, action.Name, action.UserId, action.Reason);
        return AdminUserResponse.From(profile) with { IsSuspended = suspended };
    }

    private static NotFoundException ProfileNotFound(string userId) =>
        new($"User with id {userId} not found");

    private readonly record struct AdminAction(string AdminId, string Name, string UserId, string? Reason);
}
