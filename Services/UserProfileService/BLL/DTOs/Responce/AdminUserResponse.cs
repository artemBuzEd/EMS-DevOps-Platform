namespace BLL.DTOs.Responce;

public sealed record AdminUserResponse(string UserId, string FirstName, string LastName, string? AvatarUrl, DateTime CreatedAt);
