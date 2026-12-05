using Application.Exceptions;
using Application.Events.Queries.GetEventByIdQuery;
using Common.FileStorage;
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

    public DeleteEventCommandHandler(IEventRepository eventRepository, IFileStorage fileStorage,
        ILogger<DeleteEventCommandHandler> logger, IMemoryCache cache)
    {
        _eventRepository = eventRepository;
        _fileStorage = fileStorage;
        _logger = logger;
        _cache = cache;
    }

    public async Task Handle(DeleteEventCommand request, CancellationToken cancellationToken)
    {
        var eventToDelete = await _eventRepository.GetByIdAsync(request.Id);
        if (eventToDelete is null)
            throw new NotFoundException("Event", $"Event with id {request.Id} not found");

        if (!string.IsNullOrEmpty(eventToDelete.PictureUrl))
        {
            var key = FileStorageKeyHelper.ExtractKey(eventToDelete.PictureUrl);
            if (key != null)
                await _fileStorage.DeleteAsync(key, cancellationToken);
        }

        await _eventRepository.DeleteAsync(eventToDelete.Id);
        _cache.Remove(new GetEventByIdQuery(eventToDelete.Id).CacheKey);

        if (request.AdminSubject is not null)
            _logger.LogInformation("Admin action {Action} by {AdminSubject} for event {EventId} owned by {OrganizerId}: {Reason}",
                "DeleteEvent", request.AdminSubject, eventToDelete.Id, eventToDelete.OrganizerId, request.Reason);
    }
}
