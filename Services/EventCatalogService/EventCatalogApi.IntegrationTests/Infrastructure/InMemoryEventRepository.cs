using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using Domain.Entities;
using Domain.Helpers;
using Domain.Interfaces;
using MongoDB.Bson;

namespace EventCatalogApi.IntegrationTests.Infrastructure;

public class InMemoryEventRepository : IEventRepository
{
    private readonly ConcurrentDictionary<string, Event> _store = new(StringComparer.OrdinalIgnoreCase);

    public List<string>? Journal { get; init; }

    public void Reset() => _store.Clear();

    public Action Snapshot()
    {
        var before = _store.ToArray();
        return () =>
        {
            _store.Clear();
            foreach (var (id, ev) in before) _store[id] = ev;
        };
    }

    public Task<IQueryable<Event>> GetAllAsync() => Task.FromResult(_store.Values.AsQueryable());

    public Task<Event?> GetByIdAsync(string id)
    {
        _store.TryGetValue(id, out var ev);
        return Task.FromResult(ev);
    }

    public Task AddAsync(Event @event)
    {
        if (string.IsNullOrEmpty(@event.Id))
        {
            var idProp = typeof(Domain.BaseEntity).GetProperty("Id", BindingFlags.Instance | BindingFlags.Public)!;
            idProp.SetValue(@event, ObjectId.GenerateNewId().ToString());
        }
        _store[@event.Id] = @event;
        return Task.CompletedTask;
    }

    public Task UpdateAsync(Event @event)
    {
        _store[@event.Id] = @event;
        return Task.CompletedTask;
    }

    public Task DeleteAsync(string id)
    {
        _store.TryRemove(id, out _);
        Journal?.Add("event deleted");
        return Task.CompletedTask;
    }

    public Task<IQueryable<Event>> SearchByTitleAsync(string title) =>
        Task.FromResult(_store.Values.Where(e => e.Title.Contains(title)).AsQueryable());

    public Task<IQueryable<Event>> SearchByTextAsync(string searchText) =>
        Task.FromResult(_store.Values.AsQueryable());

    public Task<PagedResult<Event>> GetUpComingEventsByCategoryAsync(string categoryName, int page, int pageSize) =>
        Task.FromResult(new PagedResult<Event>(new List<Event>(), 0, page, pageSize));

    public Task<(long Total, long Upcoming)> GetOverviewCountsAsync(DateTime utcNow, CancellationToken cancellationToken)
    {
        var events = _store.Values;
        return Task.FromResult(((long)events.Count, events.LongCount(e => e.DateRange.Start >= utcNow)));
    }

    public Task<int> CountUpcomingEventsByVenueAsync(string venueId, DateTime utcNow, CancellationToken cancellationToken)
    {
        var isNumericId = int.TryParse(venueId, CultureInfo.InvariantCulture, out var expectedId);
        var count = _store.Values.Count(e => e.DateRange.End > utcNow && (isNumericId
            ? int.TryParse(e.VenueId, CultureInfo.InvariantCulture, out var storedId) && storedId == expectedId
            : e.VenueId == venueId));
        return Task.FromResult(count);
    }

    public Task<IEnumerable<Event>> GetEventsByDateAsync(DateTime startDate, DateTime endDate) =>
        Task.FromResult<IEnumerable<Event>>(_store.Values);

    public Task<PagedResult<Event>> GetPagedEventsAsync(int page, int pageSize, string? categoryName) =>
        Task.FromResult(new PagedResult<Event>(_store.Values.ToList(), _store.Count, page, pageSize));

    // plain string matching stands in for the mongo regex query
    public Task<PagedResult<Event>> GetAdminEventsAsync(string? search, string? categoryName, string? organizerId,
        int page, int pageSize, CancellationToken cancellationToken)
    {
        var matches = _store.Values.Where(e =>
            (search is null
                || e.Title.Contains(search, StringComparison.OrdinalIgnoreCase)
                || e.Description.Contains(search, StringComparison.OrdinalIgnoreCase))
            && (categoryName is null || e.Category.Name == categoryName)
            && (organizerId is null || e.OrganizerId == organizerId))
            .ToList();
        var items = matches
            .OrderByDescending(e => e.CreatedAt)
            .ThenBy(e => e.Id, StringComparer.Ordinal)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToList();
        return Task.FromResult(new PagedResult<Event>(items, matches.Count, page, pageSize));
    }

    public Task<IEnumerable<Event>> GetByIdsAsync(IEnumerable<string> ids)
    {
        var parsedIds = ids.Select(id => ObjectId.Parse(id).ToString()).ToHashSet();
        return Task.FromResult<IEnumerable<Event>>(_store.Values.Where(e => parsedIds.Contains(e.Id)));
    }

    public Task<IEnumerable<string>> GetDistinctCategoryNamesAsync() =>
        Task.FromResult<IEnumerable<string>>(
            _store.Values
                .Select(e => e.Category.Name)
                .Distinct()
                .OrderBy(n => n)
                .ToList());
}
