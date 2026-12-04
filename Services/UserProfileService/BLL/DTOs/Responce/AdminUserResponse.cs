using DAL.Entities;

namespace BLL.DTOs.Responce;

public sealed record AdminUserResponse(
    string UserId, string FirstName, string LastName, string? AvatarUrl, DateTime CreatedAt, bool IsSuspended)
{
    public static AdminUserResponse From(UserProfile profile) => new(
        profile.user_id, profile.first_name, profile.last_name, profile.avatar_url, profile.created_at,
        profile.is_suspended);
}
