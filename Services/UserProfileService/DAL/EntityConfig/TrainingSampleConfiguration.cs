using DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DAL.EntityConfig;

public class TrainingSampleConfiguration : IEntityTypeConfiguration<TrainingSample>
{
    public void Configure(EntityTypeBuilder<TrainingSample> builder)
    {
        builder.ToTable("TrainingSample");
        builder.HasKey(sample => sample.comment_id);
        builder.Property(sample => sample.comment_id).ValueGeneratedNever();
    }
}
