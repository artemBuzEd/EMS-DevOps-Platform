using DAL.Entities;
using DAL.EntityConfig;
using DAL.Repositories.Contracts;
using Microsoft.EntityFrameworkCore;

namespace DAL.Repositories;

public class TrainingSampleRepository(UserProfileDbContext dbContext) : ITrainingSampleRepository
{
    public Task UpsertAdminDecisionAsync(UserComment comment, TrainingSampleDecision decision,
        string? reasonCode, string? note, DateTime recordedAt, CancellationToken cancellationToken) =>
        UpsertAsync(comment, LabelSource.Admin, decision, reasonCode, note, recordedAt, cancellationToken);

    public Task UpsertModelSampleAsync(UserComment comment, string reasonCode, DateTime recordedAt,
        CancellationToken cancellationToken) =>
        UpsertAsync(comment, LabelSource.Model, TrainingSampleDecision.Rejected, reasonCode, note: null,
            recordedAt, cancellationToken);

    // an admin label replaces any sample but a model label replaces only a model one
    private Task UpsertAsync(UserComment comment, LabelSource source, TrainingSampleDecision decision,
        string? reasonCode, string? note, DateTime recordedAt, CancellationToken cancellationToken) =>
        dbContext.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "TrainingSample"
                (comment_id, text, decision, reason_code, note, label_source, model_label, hate_probability,
                 offensive_probability, neither_probability, toxicity_score, model_version, created_at, updated_at)
            VALUES ({comment.id}, {comment.comment}, {(int)decision}, {reasonCode}, {note}, {(int)source},
                {comment.model_label}, {comment.hate_probability}, {comment.offensive_probability},
                {comment.neither_probability}, {comment.toxicity_score}, {comment.model_version},
                {recordedAt}, {recordedAt})
            ON CONFLICT (comment_id) DO UPDATE SET
                text = EXCLUDED.text,
                decision = EXCLUDED.decision,
                reason_code = EXCLUDED.reason_code,
                note = EXCLUDED.note,
                label_source = EXCLUDED.label_source,
                model_label = EXCLUDED.model_label,
                hate_probability = EXCLUDED.hate_probability,
                offensive_probability = EXCLUDED.offensive_probability,
                neither_probability = EXCLUDED.neither_probability,
                toxicity_score = EXCLUDED.toxicity_score,
                model_version = EXCLUDED.model_version,
                updated_at = EXCLUDED.updated_at
            WHERE EXCLUDED.label_source = {(int)LabelSource.Admin}
               OR "TrainingSample".label_source = {(int)LabelSource.Model}
            """, cancellationToken);
}
