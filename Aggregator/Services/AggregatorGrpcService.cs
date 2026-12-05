using Aggregator.DTOs;
using EventCatalogApi.Protos;
using Google.Protobuf.WellKnownTypes;
using UserProfileApi.Protos;

namespace Aggregator.Services;

public class AggregatorGrpcService
{
    private readonly ILogger<AggregatorGrpcService> _logger;
    private readonly EventCatalog.EventCatalogClient _eventClient;
    private readonly UserProfile.UserProfileClient _userProfileClient;

    public AggregatorGrpcService(ILogger<AggregatorGrpcService> logger, 
        EventCatalog.EventCatalogClient eventClient, 
        UserProfile.UserProfileClient userProfileClient)
    {
        _logger = logger;
        _eventClient = eventClient;
        _userProfileClient = userProfileClient;
    }

    public async Task<EventWithOrganizerDto> GetEventWithOrganizerDetails(string eventId)
    {
        _logger.LogInformation($"GetEventWithOrganizerDetails: {eventId}");
        var eventTask = _eventClient.GetEventAsync(new GetEventRequest { EventId = eventId });
    
        var eventResponse = await eventTask.ResponseAsync;
        
        var userTask = _userProfileClient.GetUserAsync(
            new GetUserRequest { UserId =  eventResponse.OrganizerId}); 
    
        var userResponse = await userTask.ResponseAsync;

        return new EventWithOrganizerDto
        {
            Event = new EventDto
            {
                id = eventResponse.Id,
                title = eventResponse.Title,
                description = eventResponse.Description,
                startDate = eventResponse.StartDate.ToDateTime(),
                endDate = eventResponse.EndDate.ToDateTime(),
                FullLocation = eventResponse.FullLocation,
                organizerId = eventResponse.OrganizerId,
                venueId = string.IsNullOrEmpty(eventResponse.VenueId) ? (int?)null : int.Parse(eventResponse.VenueId),
                capacity = eventResponse.Capacity
            },
            Organizer = new OrganizerDto
            {
                user_id = userResponse.UserId,
                first_name = userResponse.FirstName,
                last_name = userResponse.LastName
            }
        };
    }

    public async Task<Dictionary<string, string>> GetEventTitlesByIdsAsync(IEnumerable<string> eventIds,
        DateTime? deadline = null, CancellationToken cancellationToken = default)
    {
        var distinctIds = eventIds.Distinct().ToList();
        if (distinctIds.Count == 0)
            return new Dictionary<string, string>();

        _logger.LogInformation("gRPC GetEventsByIds called for {Count} distinct event IDs", distinctIds.Count);

        var request = new GetEventsByIdsRequest();
        request.EventIds.AddRange(distinctIds);

        var response = await _eventClient.GetEventsByIdsAsync(
            request, deadline: deadline, cancellationToken: cancellationToken);
        return response.Events.ToDictionary(e => e.Id, e => e.Title);
    }

    public async Task<Dictionary<string, EventBasicInfoResponse>> GetEventBasicInfoByIds(
        IEnumerable<string> eventIds, DateTime deadline)
    {
        var distinctIds = eventIds.Distinct().ToList();
        if (distinctIds.Count == 0)
            return new Dictionary<string, EventBasicInfoResponse>();
        
        _logger.LogInformation("gRPC GetEventBasicInfoByIds called for {Count} distinct event IDs", distinctIds.Count);
        
        var request = new GetEventsByIdsRequest();
        request.EventIds.AddRange(distinctIds);
        
        var response = await _eventClient.GetEventsByIdsAsync(request, deadline: deadline);
        return response.Events.ToDictionary(e => e.Id, e => e, StringComparer.OrdinalIgnoreCase);
    }

    public async Task<EventDetailsResponse> GetEventDetailsAsync(string eventId)
    {
        _logger.LogInformation("gRPC GetEventDetailsAsync called for: {EventId}", eventId);

        var eventCall = _eventClient.GetEventAsync(new GetEventRequest { EventId = eventId });
        var commentsCall = _userProfileClient.GetEventCommentsAsync(
            new GetEventCommentsRequest { EventId = eventId });
        var registrationsCall = _userProfileClient.GetRegisteredUsersCountAsync(
            new GetRegisteredUsersCountRequest { EventId = eventId });

        await Task.WhenAll(
            eventCall.ResponseAsync,
            commentsCall.ResponseAsync,
            registrationsCall.ResponseAsync);

        var eventResponse = await eventCall.ResponseAsync;
        var commentsResponse = await commentsCall.ResponseAsync;
        var registrationsResponse = await registrationsCall.ResponseAsync;

        return new EventDetailsResponse
        {
            Event = new EventDto
            {
                id = eventResponse.Id,
                title = eventResponse.Title,
                description = eventResponse.Description,
                startDate = eventResponse.StartDate.ToDateTime(),
                endDate = eventResponse.EndDate.ToDateTime(),
                FullLocation = eventResponse.FullLocation,
                organizerId = eventResponse.OrganizerId,
                venueId = string.IsNullOrEmpty(eventResponse.VenueId) ? (int?)null : int.Parse(eventResponse.VenueId),
                capacity = eventResponse.Capacity,
                pictureUrl = eventResponse.HasPictureUrl ? eventResponse.PictureUrl : null
            },
            Comments = commentsResponse.Comments.Select(c => new CommentDto
            {
                id = c.Id,
                user_id = c.UserId,
                event_id = c.EventId,
                comment = c.Comment,
                rating = c.Rating,
                added_at = c.AddedAt.ToDateTime(),
                is_changed = c.IsChanged,
                user = c.User == null ? null : new CommentUserDto
                {
                    user_id = c.User.UserId,
                    first_name = c.User.FirstName,
                    last_name = c.User.LastName
                }
            }),
            RegisteredUsersCount = registrationsResponse.Count
        };
    }
}