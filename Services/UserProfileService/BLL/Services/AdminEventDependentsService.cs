using BLL.DTOs.Responce;
using BLL.DTOs.Validation.CreateValidation;
using BLL.Services.Contracts;
using DAL.UoW;

namespace BLL.Services;

public class AdminEventDependentsService(IUnitOfWork unitOfWork) : IAdminEventDependentsService
{
    public async Task<EventDependents> GetAsync(string eventId, CancellationToken cancellationToken)
    {
        if (!EventIdValidation.IsValid(eventId))
            return new EventDependents(0, 0);

        eventId = eventId.ToLowerInvariant();
        var comments = await unitOfWork.UserCommentRepository.CountAsync(cancellationToken,
            comment => comment.event_id.ToLower() == eventId);
        var calendarEntries = await unitOfWork.UserEventCalendarRepository.CountAsync(cancellationToken,
            entry => entry.event_id.ToLower() == eventId);
        return new EventDependents(comments, calendarEntries);
    }
}
