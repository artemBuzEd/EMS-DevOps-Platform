using Application.Exceptions;
using Application.Events.Queries.GetEventByIdQuery;
using Common.FileStorage;
using Common.Messaging;
using Domain.Entities;
using Domain.Interfaces;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Caching.Memory;

namespace Application.Events.Commands.DeleteEvent;

public class DeleteEventCommandHandler : IRequestHandler<DeleteEventCommand>
{
    private readonly IEventRepository _eventRepository;
    private readonly IFileStorage _fileStorage;
    private readonly ILogger<DeleteEventCommandHandler> _logger;
    private readonly IMemoryCache _cache;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IOutboxRepository _outbox;

    public DeleteEventCommandHandler(IEventRepository eventRepository, IFileStorage fileStorage,
        ILogger<DeleteEventCommandHandler> logger, IMemoryCache cache, IUnitOfWork unitOfWork,
        IOutboxRepository outbox)
    {
        _eventRepository = eventRepository;
        _fileStorage = fileStorage;
        _logger = logger;
        _cache = cache;
        _unitOfWork = unitOfWork;
        _outbox = outbox;
    }

    public async Task Handle(DeleteEventCommand request, CancellationToken cancellationToken)
    {
        var eventToDelete = await _eventRepository.GetByIdAsync(request.Id);
        if (eventToDelete is null)
            throw new NotFoundException("Event", $"Event with id {request.Id} not found");

        await DeleteAndAnnounceAsync(eventToDelete.Id, request.CorrelationId, cancellationToken);
        _cache.Remove(new GetEventByIdQuery(eventToDelete.Id).CacheKey);

        if (request.AdminSubject is not null)
            _logger.LogInformation("Admin action {Action} by {AdminSubject} for event {EventId} owned by {OrganizerId}: {Reason}",
                "DeleteEvent", request.AdminSubject, eventToDelete.Id, eventToDelete.OrganizerId, request.Reason);

        await DeletePictureAsync(eventToDelete);
    }

    // the delete and its message are stored together or not at all
    private async Task DeleteAndAnnounceAsync(string eventId, string? correlationId,
        CancellationToken cancellationToken)
    {
        var deletedAt = DateTime.UtcNow;
        var message = EventDeleted.For(eventId, deletedAt, correlationId);

        await _unitOfWork.BeginTransactionAsync(cancellationToken);
        try
        {
            await _eventRepository.DeleteAsync(eventId);
            await _outbox.AddAsync(new OutboxMessage
            {
                Id = message.MessageId.ToString(),
                RoutingKey = EventsTopology.EventDeletedKey,
                CorrelationId = message.CorrelationId,
                Payload = message.ToJson(),
                CreatedAt = deletedAt
            }, cancellationToken);
            // a caller who disconnects now must not leave it unknown whether the event is gone
            await _unitOfWork.CommitTransactionAsync(CancellationToken.None);
        }
        catch
        {
            await _unitOfWork.AbortTransactionAsync(CancellationToken.None);
            throw;
        }
    }

    private async Task DeletePictureAsync(Event deleted)
    {
        if (string.IsNullOrEmpty(deleted.PictureUrl))
            return;

        var key = FileStorageKeyHelper.ExtractKey(deleted.PictureUrl);
        if (key is null)
            return;

        try
        {
            // the event is already gone so a cancelled request must not leave the file behind
            await _fileStorage.DeleteAsync(key, CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not delete the picture {Key} of deleted event {EventId}", key, deleted.Id);
        }
    }
}
