using Domain.Interfaces;
using EventCatalogApi.Seeding;
using Infrastructure;
using Infrastructure.Common;
using Infrastructure.Configuration;
using Infrastructure.DbContext;
using Infrastructure.Repositories;
using MongoDB.Driver;

namespace Check.MongoDbDI;


public static class MongoDbDiInjection
{
    public static IServiceCollection AddMongoDb(this IServiceCollection serviceCollection, IConfiguration configuration)
    {
        BsonConfiguration.Configure();
        
        // var connectionString = configuration.GetConnectionString("MongoDb");
        var connectionString = configuration.GetConnectionString("EventCatalogDb");
        var dbName = configuration["MongoDb:DatabaseName"];

        serviceCollection.AddSingleton<IMongoClient>(sp =>
        {
            var settings = MongoClientSettings.FromConnectionString(connectionString);
            return new MongoClient(settings);
        });

        serviceCollection.AddScoped<IMongoDatabase>(sp =>
        {
            var client = sp.GetRequiredService<IMongoClient>();
            return client.GetDatabase(dbName);
        });
        
        serviceCollection.AddScoped<MongoDbContext>();

        // Register Unit of Work
        serviceCollection.AddScoped<IMongoUnitOfWork, UnitOfWork>();
        serviceCollection.AddScoped<IUnitOfWork>(sp => sp.GetRequiredService<IMongoUnitOfWork>());

        // Register Repositories
        serviceCollection.AddScoped<IEventRepository, EventRepository>();
        serviceCollection.AddScoped<IOutboxRepository, OutboxRepository>();

        return serviceCollection;
    }
    
    public static async Task InitializeDatabaseAsync(IServiceProvider serviceProvider)
    {
        await serviceProvider.GetRequiredService<MongoDbContext>().EnsureIndexesAsync();

        // Seed the curated demo dataset (no-op if events already exist).
        await EventSeeder.SeedAsync(serviceProvider);
    }
}
