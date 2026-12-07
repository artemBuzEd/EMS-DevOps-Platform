using System.Text.Json.Serialization;

namespace Aggregator.DTOs;

// Deleted means EventCatalog answered without the event. Unknown means it couldn't be checked.
[JsonConverter(typeof(JsonStringEnumConverter<EventState>))]
public enum EventState
{
    Found,
    Deleted,
    Unknown
}

public sealed record AdminCommentRow(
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
    string? ModelVersion,
    string? EventTitle,
    EventState EventState);

public sealed record AdminCommentsResponse(IReadOnlyList<AdminCommentRow> Items, int TotalCount, int Page, int PageSize);
