namespace BLL.DTOs.Responce;

public sealed record CommentModerationResult(
    IReadOnlyList<int> Changed,
    IReadOnlyList<int> Skipped,
    IReadOnlyList<int> NotFound,
    IReadOnlyList<int> Stale);
