using Xunit;
using DAL.EntityConfig;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace UserProfileService.Tests.UnitTests;

// The SQLite and in-memory tests build their schema from the model, so they can't notice a
// migration that drifted from it. Production builds the schema from migrations on Postgres.
public class MigrationsTests
{
    // Nothing connects: both checks only compare the model with the migrations' snapshot.
    private static UserProfileDbContext PostgresContext() =>
        new(new DbContextOptionsBuilder<UserProfileDbContext>()
            .UseNpgsql("Host=localhost;Database=never-connected").Options);

    [Fact]
    public void MigrationsProduceExactlyTheCurrentModel()
    {
        using var context = PostgresContext();

        context.Database.HasPendingModelChanges().Should().BeFalse(
            "a migration is missing; run `dotnet ef migrations add <Name>` for DAL");
    }
}
