using DAL.Entities;

namespace DAL.Repositories.Contracts;

public interface ITrainingSampleRepository
{
    Task UpsertAdminDecisionAsync(int commentId, string text, TrainingSampleDecision decision,
        string? reasonCode, string? note, DateTime recordedAt, CancellationToken cancellationToken);
}
