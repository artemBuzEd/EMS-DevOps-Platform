using DAL.Entities;
using DAL.Entities.HelpModels;
using DAL.EntityConfig;
using DAL.Helpers;
using DAL.Repositories.Contracts;
using Microsoft.EntityFrameworkCore;

namespace DAL.Repositories;

public class UserProfileRepository : GenericRepository<UserProfile>, IUserProfileRepository
{
    public UserProfileRepository(UserProfileDbContext userProfileDbContext) : base(userProfileDbContext)
    {
        
    }

    public async Task<UserProfile?> GetByIdAsync(string id)
    {
        return await _context.UserProfiles.AsNoTracking().FirstOrDefaultAsync(u => u.user_id == id);
    }

    public async Task<IEnumerable<UserProfile?>> GetByName(string firstName, string lastName)
    {
        return await _context.UserProfiles.AsNoTracking().Where(u =>
            u.first_name.ToLower() == firstName.ToLower() && u.last_name.ToLower() == lastName.ToLower()).ToListAsync();
    }

    public async Task<UserProfile> GetByIdWithAllComments(string id)
    {
        var user = await _context.UserProfiles
            .FirstOrDefaultAsync(u => u.user_id == id);

        if (user == null)
        {
            throw new InvalidOperationException($"User not found with this id: {id}");
        }
        
        await _context.UserComments.Where(u => u.user_id == user.user_id).LoadAsync();

        return user;
    }

    public async Task<IEnumerable<UserProfile?>> GetByIdWithAllEventCalendars(string id)
    {
        return await _context.UserProfiles.AsNoTracking()
            .Where(u => u.user_id == id)
            .Include(u => u.EventCalendar).ToListAsync();
    }

    public async Task<PagedList<UserProfile>> GetForAdminAsync(AdminUserParameters parameters, CancellationToken cancellationToken)
    {
        var query = _table.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(parameters.Search))
        {
            var term = parameters.Search.Trim().ToLower();
            query = query.Where(u => u.first_name.ToLower().Contains(term) || u.last_name.ToLower().Contains(term));
        }

        if (parameters.Suspended is { } suspended)
            query = query.Where(u => u.is_suspended == suspended);

        query = query.OrderByDescending(u => u.created_at).ThenBy(u => u.user_id);
        return await PagedList<UserProfile>.ToPagedListAsync(query, parameters.Page, parameters.PageSize, cancellationToken);
    }

    public async Task<bool> SetSuspendedAsync(string userId, bool suspended, CancellationToken cancellationToken)
    {
        var updated = await _table.Where(u => u.user_id == userId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(u => u.is_suspended, suspended), cancellationToken);
        return updated == 1;
    }

}
