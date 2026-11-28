using BLL.DTOs.Responce;

namespace BLL.Services.Contracts;

public interface IAdminOverviewService
{
    Task<UserOverviewCounts> GetCountsAsync(CancellationToken cancellationToken);
}
