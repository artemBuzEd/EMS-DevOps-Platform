using DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DAL.EntityConfig;

public class ModerationResultConfiguration : IEntityTypeConfiguration<ModerationResult>
{
    public void Configure(EntityTypeBuilder<ModerationResult> builder)
    {
        builder.ToTable("ModerationResult");
        builder.HasKey(result => result.id);
        builder.HasIndex(result => result.message_id).IsUnique();
        builder.HasIndex(result => result.comment_id);
    }
}
