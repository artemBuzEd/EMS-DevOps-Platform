using Domain.Entities;
using MongoDB.Driver;

namespace Infrastructure.DbContext;

public class MongoDbContext
{
    private readonly IMongoDatabase _database;
    public IMongoCollection<Event> Events => _database.GetCollection<Event>("events");
    public IMongoCollection<EventCategory> EventCategories => _database.GetCollection<EventCategory>("event_categories");
    public IMongoCollection<OutboxMessage> Outbox => _database.GetCollection<OutboxMessage>("outbox");

    public MongoDbContext(IMongoDatabase database)
    {
        if(database is null)
            throw new ArgumentNullException(nameof(database));
        _database = database;
    }

    public async Task EnsureIndexesAsync()
    {
        await Events.Indexes.CreateOneAsync(new CreateIndexModel<Event>(Builders<Event>.IndexKeys.Ascending(e => e.VenueId)));
        await Outbox.Indexes.CreateOneAsync(new CreateIndexModel<OutboxMessage>(
            Builders<OutboxMessage>.IndexKeys.Ascending(m => m.SentAt).Ascending(m => m.CreatedAt)));
    }
}
