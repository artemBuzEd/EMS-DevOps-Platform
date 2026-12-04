using DAL.EntityConfig;
using DAL.Repositories;
using FluentAssertions;
using UserProfileService.Tests.Helpers;
using Xunit;

namespace UserProfileService.Tests.UnitTests;

public class UserProfileRepositoryTests : IDisposable
{
    private readonly UserProfileDbContext context;
    private readonly UserProfileRepository _sut;
    

    public UserProfileRepositoryTests()
    {
        context = DbContextFactory.Create();
        _sut = new UserProfileRepository(context);
    }
    
    [Fact]
    public async Task GetByName_ExistingNames_ShouldReturnUserProfiles()
    {
        var entities = TestUserProfileDataBuilder.CreateEntities();
        await context.UserProfiles.AddRangeAsync(entities);
        await context.SaveChangesAsync();

        var result = await _sut.GetByName("John", "Doe");
        
        var userProfiles = result.ToList();
        userProfiles.Should().NotBeNull();
        userProfiles.Should().BeEquivalentTo(entities);
        userProfiles.Count.Should().Be(entities.Count());
    }
    
    [Fact]
    public async Task GetByName_NonExistingNames_ShouldReturnEmptyList()
    {
        var entities = TestUserProfileDataBuilder.CreateEntities();
        await context.UserProfiles.AddRangeAsync(entities);
        await context.SaveChangesAsync();
        
        var result = await _sut.GetByName("Alice", "Alice");
        
        var userProfiles = result.ToList();
        Assert.Empty(userProfiles);
    }
    
    public void Dispose() => context.Dispose();
    
}
