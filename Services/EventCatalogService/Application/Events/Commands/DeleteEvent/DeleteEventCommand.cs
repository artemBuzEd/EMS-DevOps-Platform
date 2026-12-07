using MediatR;

namespace Application.Events.Commands.DeleteEvent;

public record DeleteEventCommand(string Id, string? Reason = null, string? AdminSubject = null,
    string? CorrelationId = null) : IRequest;
