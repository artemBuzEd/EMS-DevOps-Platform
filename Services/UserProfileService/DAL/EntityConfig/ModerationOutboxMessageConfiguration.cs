using DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DAL.EntityConfig;

public class ModerationOutboxMessageConfiguration : IEntityTypeConfiguration<ModerationOutboxMessage>
{
    public void Configure(EntityTypeBuilder<ModerationOutboxMessage> builder)
    {
        builder.ToTable("ModerationOutbox");
        builder.HasKey(message => message.id);
        builder.HasIndex(message => message.message_id).IsUnique();
        builder.HasIndex(message => message.moderation_attempt_id);
        builder.HasIndex(message => message.sent_at);
    }
}
