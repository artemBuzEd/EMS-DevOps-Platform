using System.Security.Claims;
using System.Text.Json;
using Application.DTOs;
using Application.Events.Commands.CreateEvent;
using Application.Events.Commands.DeleteEvent;
using Application.Events.Commands.UpdateEvent;
using Application.Events.Queries.GetAdminEventsQuery;
using Application.Events.Queries.GetEventOverviewCountsQuery;
using Application.Events.Queries.GetAllEventsByDateRangeQuery;
using Application.Events.Queries.GetAllEventsQuery;
using Application.Events.Queries.GetCategoryNamesQuery;
using Application.Events.Queries.GetEventByIdQuery;
using Application.Events.Queries.GetEventByText;
using Application.Events.Queries.GetEventsByTitleQuery;
using Application.Events.Queries.GetUpComingEventsQuery;
using Check.DTOs.Request;
using Check.Request;
using Common.FileStorage;
using Domain.Helpers;
using Domain.Interfaces;
using Domain.ValueObjects;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Check.Controllers;
public class EventsController : BaseApiController
{
    private readonly IEventRepository _eventRepository;
    private readonly IFileStorage _fileStorage;

    public EventsController(IMediator mediator, IEventRepository eventRepository, IFileStorage fileStorage) : base(mediator)
    {
        _eventRepository = eventRepository;
        _fileStorage = fileStorage;
    }

    [AllowAnonymous]
    [HttpGet]
    public async Task<IActionResult> GetAllEventsAsync(
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 10,
        [FromQuery] string? categoryNameFilter = null,
        CancellationToken cancellationToken = default
    )
    {
        var query = new GetAllEventsQuery(pageNumber, pageSize, categoryNameFilter);
        return await HandleRequest<GetAllEventsQuery, PagedResult<EventMiniDto>>(query, cancellationToken);
    }

    [AllowAnonymous]
    [HttpGet("categories")]
    public async Task<IActionResult> GetCategoryNames(CancellationToken cancellationToken = default)
    {
        var query = new GetCategoryNamesQuery();
        return await HandleRequest<GetCategoryNamesQuery, IEnumerable<string>>(query, cancellationToken);
    }

    [Authorize(Roles = "admin")]
    [HttpGet("admin")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> GetAdminEvents(
        [FromQuery] string? search,
        [FromQuery] string? category,
        [FromQuery] string? organizerId,
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        CancellationToken cancellationToken)
    {
        var query = new GetAdminEventsQuery(search, category, organizerId, page ?? 1, pageSize ?? 20);
        try
        {
            return Ok(await Mediator.Send(query, cancellationToken));
        }
        catch (FluentValidation.ValidationException ex)
        {
            return BadRequest(new { message = string.Join(" ", ex.Errors.Select(e => e.ErrorMessage)) });
        }
    }

    [Authorize(Roles = "admin")]
    [HttpGet("admin/overview-counts")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public Task<EventOverviewCounts> GetOverviewCounts(CancellationToken cancellationToken) =>
        Mediator.Send(new GetEventOverviewCountsQuery(), cancellationToken);

    [AllowAnonymous]
    [HttpGet("upcoming")]
    public async Task<IActionResult> GetUpcomingEvents(
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 10,
        [FromQuery] string? categoryNameFilter = null,
        CancellationToken cancellationToken = default
    )
    {
        var query = new GetUpcomingEventsQuery(pageNumber, pageSize, categoryNameFilter);
        return await HandleRequest<GetUpcomingEventsQuery, PagedResult<EventDto>>(query, cancellationToken);
    }

    [AllowAnonymous]
    [HttpGet("{id}"), ActionName("GetById")]
    public async Task<IActionResult> GetByEventId(string id)
    {
        var query = new GetEventByIdQuery(id);
        return await HandleRequest<GetEventByIdQuery, EventDto>(query);
    }

    [AllowAnonymous]
    [HttpGet("title/{title}")]
    public async Task<IActionResult> GetAllEventsByTitle(string title)
    {
        var query = new GetEventsByTitleQuery(title);
        return await HandleRequest<GetEventsByTitleQuery, IEnumerable<EventMiniDto>>(query);
    }

    [AllowAnonymous]
    [HttpGet("dateRange/{startDate}/{endDate}")]
    public async Task<IActionResult> GetAllEventsByDateRange(DateTime startDate, DateTime endDate)
    {
        DateRangeRequest dateRangeRequest = new DateRangeRequest(startDate, endDate);
        var query = new GetAllEventsByDateRangeQuery(dateRangeRequest.StartDate, dateRangeRequest.EndDate);
        return await HandleRequest<GetAllEventsByDateRangeQuery, IEnumerable<EventDto>>(query);
    }

    [AllowAnonymous]
    [HttpGet("searchText/{text}")]
    public async Task<IActionResult> GetAllEventsBySearchText(string text)
    {
        var query = new GetEventsByTextQuery(text);
        return await HandleRequest<GetEventsByTextQuery, IEnumerable<EventMiniDto>>(query);
    }

    [Authorize(Policy = "CanCreateEvent")]
    [HttpPost]
    public async Task<IActionResult> CreateEvent(
        [FromBody] CreateEventRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var organizerId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        
        var command = new CreateEventCommand(
            request.Title,
            request.Description,
            new EventDateRange(request.StartDate, request.EndDate),
            new Location(request.Address, request.City, request.Country),
            request.CategoryName,
            request.CategoryDescription,
            organizerId,
            request.VenueId,
            request.Capacity
        );

        return await HandleCommand(command, cancellationToken);
    }

    [Authorize(Policy = "EventOwner")]
    [HttpPut("fullUpdate/{id}")]
    public async Task<IActionResult> UpdateFullEvent(
        string id,
        [FromBody] UpdateEventRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var command = new UpdateEventCommand(
            id,
            request.Title,
            request.Description,
            new Location(request.Address, request.City, request.Country),
            new EventDateRange(request.StartDate, request.EndDate),
            request.Capacity
        );

        return await HandleCommand(command, cancellationToken);
    }

    [Authorize(Policy = "EventOwner")]
    [HttpDelete("{id}")]
    public async Task<IActionResult> DeleteEvent(string id, CancellationToken cancellationToken = default)
    {
        string? reason = null;
        string? adminSubject = null;
        if (User.IsInRole("admin"))
        {
            try
            {
                var request = await Request.ReadFromJsonAsync<DeleteEventRequest>(cancellationToken);
                reason = request?.Reason?.Trim();
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException)
            {
                return BadRequest(new { message = "A reason is required to delete an event." });
            }

            if (string.IsNullOrWhiteSpace(reason))
                return BadRequest(new { message = "A reason is required to delete an event." });
            if (reason.Length > 500)
                return BadRequest(new { message = "The reason must be 500 characters or fewer." });
            adminSubject = User.FindFirstValue(ClaimTypes.NameIdentifier);
        }

        var correlationId = Request.Headers["X-Correlation-Id"].FirstOrDefault();
        var command = new DeleteEventCommand(id, reason, adminSubject, correlationId);
        return await HandleDeleteCommand<DeleteEventCommand>(command, cancellationToken);
    }

    // TODO: gate by auth once policy lands (currently CanCreateEvent)
    [Authorize(Policy = "CanCreateEvent")]
    [HttpPost("{id}/picture")]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<IActionResult> UploadPicture(string id, IFormFile file, CancellationToken cancellationToken = default)
    {
        var eventEntity = await _eventRepository.GetByIdAsync(id);
        if (eventEntity is null)
            return NotFound(new { message = $"Event with id {id} not found" });

        return await ValidateAndStoreImageAsync(eventEntity, file, cancellationToken)
               ?? Ok(new { imageUrl = eventEntity.PictureUrl });
    }

    // TODO: gate by auth once policy lands (currently CanCreateEvent)
    [Authorize(Policy = "CanCreateEvent")]
    [HttpPost("multipart")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<IActionResult> CreateEventMultipart(
        [FromForm] CreateEventMultipartRequest request,
        CancellationToken cancellationToken = default)
    {
        var organizerId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;

        var command = new CreateEventCommand(
            request.Title,
            request.Description,
            new EventDateRange(request.StartDate, request.EndDate),
            new Location(request.Address, request.City, request.Country),
            request.CategoryName,
            request.CategoryDescription,
            organizerId,
            request.VenueId,
            request.Capacity
        );

        string id;
        try
        {
            id = await Mediator.Send(command, cancellationToken);
        }
        catch (Domain.Exceptions.DomainException ex)
        {
            return BadRequest(new { message = ex.Message });
        }

        if (request.Image is { Length: > 0 })
        {
            var eventEntity = await _eventRepository.GetByIdAsync(id);
            if (eventEntity is null)
                return StatusCode(500, new { message = "Event was created but could not be loaded for image attach." });

            var failure = await ValidateAndStoreImageAsync(eventEntity, request.Image, cancellationToken);
            if (failure != null)
                return failure;
        }

        return CreatedAtAction("GetById", new { id }, new { id });
    }

    // TODO: gate by auth once policy lands (currently EventOwner)
    [Authorize(Policy = "EventOwner")]
    [HttpPut("multipart/fullUpdate/{id}")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<IActionResult> UpdateEventMultipart(
        string id,
        [FromForm] UpdateEventMultipartRequest request,
        CancellationToken cancellationToken = default)
    {
        var command = new UpdateEventCommand(
            id,
            request.Title,
            request.Description,
            new Location(request.Address, request.City, request.Country),
            new EventDateRange(request.StartDate, request.EndDate),
            request.Capacity
        );

        try
        {
            await Mediator.Send(command, cancellationToken);
        }
        catch (Application.Exceptions.NotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (Domain.Exceptions.DomainException ex)
        {
            return BadRequest(new { message = ex.Message });
        }

        if (request.Image is { Length: > 0 })
        {
            var eventEntity = await _eventRepository.GetByIdAsync(id);
            if (eventEntity is null)
                return NotFound(new { message = $"Event with id {id} not found" });

            var failure = await ValidateAndStoreImageAsync(eventEntity, request.Image, cancellationToken);
            if (failure != null)
                return failure;
        }

        return NoContent();
    }

    private async Task<IActionResult?> ValidateAndStoreImageAsync(
        Domain.Entities.Event eventEntity,
        IFormFile file,
        CancellationToken cancellationToken)
    {
        if (file.Length == 0)
            return BadRequest(new { message = "Empty file upload is not allowed." });

        await using var stream = file.OpenReadStream();
        var result = ImageValidator.Validate(stream, file.ContentType, file.Length);

        switch (result)
        {
            case ImageValidationResult.TooLarge:
                return StatusCode(StatusCodes.Status413PayloadTooLarge,
                    new { message = "File size exceeds 5 MB limit." });
            case ImageValidationResult.UnsupportedType:
            case ImageValidationResult.InvalidMagicBytes:
                return StatusCode(StatusCodes.Status415UnsupportedMediaType,
                    new { message = "Only JPEG, PNG, and WebP images are allowed." });
        }

        stream.Position = 0;
        var ext = ImageValidator.GetExtension(file.ContentType);
        var fileName = $"events/{eventEntity.Id}-{Guid.NewGuid()}{ext}";

        if (!string.IsNullOrEmpty(eventEntity.PictureUrl))
        {
            var oldKey = FileStorageKeyHelper.ExtractKey(eventEntity.PictureUrl);
            if (oldKey != null)
                await _fileStorage.DeleteAsync(oldKey, cancellationToken);
        }

        var key = await _fileStorage.SaveAsync(stream, fileName, file.ContentType, cancellationToken);
        var imageUrl = _fileStorage.GetPublicUrl(key);
        eventEntity.SetPictureUrl(imageUrl);
        await _eventRepository.UpdateAsync(eventEntity);

        return null;
    }

    [AllowAnonymous]
    [HttpGet("{id}/picture")]
    public async Task<IActionResult> GetPicture(string id)
    {
        var eventEntity = await _eventRepository.GetByIdAsync(id);
        if (eventEntity is null)
            return NotFound(new { message = $"Event with id {id} not found" });

        if (string.IsNullOrEmpty(eventEntity.PictureUrl))
            return NotFound(new { message = "No picture set for this event." });

        return Ok(new { imageUrl = eventEntity.PictureUrl });
    }

    [Authorize(Policy = "EventOwner")]
    [HttpDelete("{id}/picture")]
    public async Task<IActionResult> DeletePicture(string id, CancellationToken cancellationToken = default)
    {
        var eventEntity = await _eventRepository.GetByIdAsync(id);
        if (eventEntity is null)
            return NotFound(new { message = $"Event with id {id} not found" });

        if (!string.IsNullOrEmpty(eventEntity.PictureUrl))
        {
            var oldKey = FileStorageKeyHelper.ExtractKey(eventEntity.PictureUrl);
            if (oldKey != null)
                await _fileStorage.DeleteAsync(oldKey, cancellationToken);
            eventEntity.SetPictureUrl(null);
            await _eventRepository.UpdateAsync(eventEntity);
        }

        return NoContent();
    }
}
