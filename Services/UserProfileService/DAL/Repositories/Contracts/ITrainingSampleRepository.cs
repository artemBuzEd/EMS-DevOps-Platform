using DAL.Entities;

namespace DAL.Repositories.Contracts;

public interface ITrainingSampleRepository
{
    Task UpsertAdminDecisionAsync(UserComment comment, TrainingSampleDecision decision,
        string? reasonCode, string? note, DateTime recordedAt, CancellationToken cancellationToken);

    // leaves an admin sample as it is
    Task UpsertModelSampleAsync(UserComment comment, string reasonCode, DateTime recordedAt,
        CancellationToken cancellationToken);
}
