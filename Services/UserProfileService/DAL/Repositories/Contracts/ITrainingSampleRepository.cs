using DAL.Entities;

namespace DAL.Repositories.Contracts;

public interface ITrainingSampleRepository
{
    Task UpsertAdminDecisionAsync(UserComment comment, TrainingSampleDecision decision,
        string? reasonCode, string? note, DateTime recordedAt, CancellationToken cancellationToken);
}
