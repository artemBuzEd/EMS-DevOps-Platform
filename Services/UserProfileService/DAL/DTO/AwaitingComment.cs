using DAL.Entities;

namespace DAL.DTO;

public sealed record AwaitingComment(UserComment Comment, DateTime? Since);
