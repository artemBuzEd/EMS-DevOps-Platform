using BLL.DTOs.Responce;

namespace BLL.Services.Contracts;

public interface IAdminUserService
{
    Task<AdminUserResponse> SetOrganizerAsync(string adminId, string userId, bool grant, CancellationToken cancellationToken);
    Task<AdminUserResponse> SuspendAsync(string adminId, string userId, string? reason, CancellationToken cancellationToken);
    Task<AdminUserResponse> UnsuspendAsync(string adminId, string userId, CancellationToken cancellationToken);
    Task<AdminUserResponse> ResyncAsync(string adminId, string userId, CancellationToken cancellationToken);
}
