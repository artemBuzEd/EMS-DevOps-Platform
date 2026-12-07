namespace BLL.DTOs.Responce;

public sealed record AdminCommentResponse(
    int Id,
    string AuthorId,
    string AuthorFirstName,
    string AuthorLastName,
    string EventId,
    string Text,
    int Rating,
    DateTime AddedAt,
    string Status,
    int Version,
    string? ReasonCode,
    string? ModelLabel,
    double? ToxicityScore,
    double? HateProbability,
    string? ModelVersion);
