using DAL.Entities;
using DAL.EntityConfig;
using DAL.Repositories.Contracts;
using Microsoft.EntityFrameworkCore;

namespace DAL.Repositories;

public class TrainingSampleRepository(UserProfileDbContext dbContext) : ITrainingSampleRepository
{
    public Task UpsertAdminDecisionAsync(int commentId, string text, TrainingSampleDecision decision,
        string? reasonCode, string? note, DateTime recordedAt, CancellationToken cancellationToken) =>
        dbContext.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "TrainingSample"
                (comment_id, text, decision, reason_code, note, label_source, created_at, updated_at)
            VALUES ({commentId}, {text}, {(int)decision}, {reasonCode}, {note}, {(int)LabelSource.Admin},
                {recordedAt}, {recordedAt})
            ON CONFLICT (comment_id) DO UPDATE SET
                text = EXCLUDED.text,
                decision = EXCLUDED.decision,
                reason_code = EXCLUDED.reason_code,
                note = EXCLUDED.note,
                label_source = EXCLUDED.label_source,
                updated_at = EXCLUDED.updated_at
            """, cancellationToken);
}
