namespace Domain.Entities;

public class OutboxMessage
{
    public required string Id { get; init; }
    public required string RoutingKey { get; init; }
    public required string CorrelationId { get; init; }
    public required string Payload { get; init; }
    public required DateTime CreatedAt { get; init; }
    public DateTime? SentAt { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
}
