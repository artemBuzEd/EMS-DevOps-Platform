using DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DAL.EntityConfig;

public class ModerationPolicyConfiguration : IEntityTypeConfiguration<ModerationPolicy>
{
    public void Configure(EntityTypeBuilder<ModerationPolicy> builder)
    {
        builder.ToTable("moderation_policy", table =>
        {
            table.HasCheckConstraint("CK_moderation_policy_single_row", $"id = {ModerationPolicy.SingletonId}");
            table.HasCheckConstraint("CK_moderation_policy_review_range",
                "review_threshold >= 0 AND review_threshold <= 1");
            table.HasCheckConstraint("CK_moderation_policy_reject_range",
                "reject_threshold >= 0 AND reject_threshold <= 1");
            table.HasCheckConstraint("CK_moderation_policy_hate_review_range",
                "hate_review_threshold >= 0 AND hate_review_threshold <= 1");
            table.HasCheckConstraint("CK_moderation_policy_review_below_reject",
                "review_threshold < reject_threshold");
            table.HasCheckConstraint("CK_moderation_policy_hate_review_below_review",
                "hate_review_threshold < review_threshold");
        });
        builder.HasKey(policy => policy.id);
        builder.Property(policy => policy.id).ValueGeneratedNever();
        // without a numeric column sqlite compares the thresholds as text
        builder.Property(policy => policy.review_threshold).HasColumnType("numeric");
        builder.Property(policy => policy.reject_threshold).HasColumnType("numeric");
        builder.Property(policy => policy.hate_review_threshold).HasColumnType("numeric");
        builder.HasData(Initial);
    }

    public static ModerationPolicy Initial => new()
    {
        mode = ModerationMode.Normal,
        review_threshold = 0.80m,
        reject_threshold = 0.90m,
        hate_review_threshold = 0.30m,
        auto_reject_enabled = false,
        version = 1,
        updated_at = new DateTime(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc)
    };
}
