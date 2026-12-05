using BLL.DTOs.Responce;

namespace BLL.Services.Contracts;

public interface IAdminEventDependentsService
{
    Task<EventDependents> GetAsync(string eventId, CancellationToken cancellationToken);
}
