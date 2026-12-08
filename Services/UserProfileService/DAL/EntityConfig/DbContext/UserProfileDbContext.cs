using DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace DAL.EntityConfig;

public class UserProfileDbContext : DbContext
{
    public virtual DbSet<UserProfile> UserProfiles { get; set; } = null!;
    public virtual DbSet<UserEventCalendar> UserEventCalendars { get; set; } = null!;
    public virtual DbSet<UserComment> UserComments { get; set; } = null!;
    public virtual DbSet<TrainingSample> TrainingSamples { get; set; } = null!;
    public virtual DbSet<ModerationOutboxMessage> ModerationOutbox { get; set; } = null!;
    public virtual DbSet<ModerationResult> ModerationResults { get; set; } = null!;
    public virtual DbSet<ModerationPolicy> ModerationPolicies { get; set; } = null!;
    public virtual DbSet<ModerationPolicyHistory> ModerationPolicyHistory { get; set; } = null!;

    public UserProfileDbContext(DbContextOptions<UserProfileDbContext> options) : base(options)
    {
        
    }
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(GetType().Assembly);
    }
}
