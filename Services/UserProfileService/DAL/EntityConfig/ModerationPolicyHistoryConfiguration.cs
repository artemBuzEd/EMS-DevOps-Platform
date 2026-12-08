using DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DAL.EntityConfig;

public class ModerationPolicyHistoryConfiguration : IEntityTypeConfiguration<ModerationPolicyHistory>
{
    public void Configure(EntityTypeBuilder<ModerationPolicyHistory> builder)
    {
        builder.ToTable("moderation_policy_history");
        builder.HasKey(change => change.version);
        builder.Property(change => change.version).ValueGeneratedNever();
        builder.Property(change => change.review_threshold).HasColumnType("numeric");
        builder.Property(change => change.reject_threshold).HasColumnType("numeric");
        builder.Property(change => change.hate_review_threshold).HasColumnType("numeric");
        builder.HasData(ModerationPolicyHistory.Of(ModerationPolicyConfiguration.Initial, "initial policy"));
    }
}
