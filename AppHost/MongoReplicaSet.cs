using Aspire.Hosting.ApplicationModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using MongoDB.Bson;
using MongoDB.Driver;

public static class MongoReplicaSet
{
    private const string StartScript = "/usr/local/share/mongo/start-replica-set.sh";

    public static IResourceBuilder<MongoDBServerResource> WithSingleNodeReplicaSet(
        this IResourceBuilder<MongoDBServerResource> mongo)
    {
        var healthCheck = $"{mongo.Resource.Name}_primary";
        mongo.ApplicationBuilder.Services.AddHealthChecks()
            .AddAsyncCheck(healthCheck, token => CheckPrimaryAsync(mongo.Resource, token));

        // the built in check follows the member address which the host cannot reach
        foreach (var builtIn in mongo.Resource.Annotations.OfType<HealthCheckAnnotation>().ToList())
            mongo.Resource.Annotations.Remove(builtIn);

        return mongo
            .WithBindMount("../mongo/start-replica-set.sh", StartScript, isReadOnly: true)
            .WithEntrypoint("bash")
            .WithArgs(context => context.Args.Insert(0, StartScript))
            .WithHealthCheck(healthCheck);
    }

    // initiates the set the first time and stays unhealthy until it has a primary
    private static async Task<HealthCheckResult> CheckPrimaryAsync(MongoDBServerResource mongo,
        CancellationToken cancellationToken)
    {
        var settings = MongoClientSettings.FromConnectionString(
            await mongo.ConnectionStringExpression.GetValueAsync(cancellationToken));
        settings.DirectConnection = true;
        settings.ServerSelectionTimeout = TimeSpan.FromSeconds(3);
        using var client = new MongoClient(settings);
        var admin = client.GetDatabase("admin");

        try
        {
            await RunAsync(new BsonDocument("replSetGetStatus", 1));
        }
        catch (MongoCommandException ex) when (ex.CodeName == "NotYetInitialized")
        {
            var member = new BsonDocument { { "_id", 0 }, { "host", "localhost:27017" } };
            await RunAsync(new BsonDocument("replSetInitiate",
                new BsonDocument { { "_id", "rs0" }, { "members", new BsonArray { member } } }));
        }

        var hello = await RunAsync(new BsonDocument("hello", 1));
        return hello["isWritablePrimary"].AsBoolean
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy("The replica set has no primary yet");

        Task<BsonDocument> RunAsync(BsonDocument command) =>
            admin.RunCommandAsync<BsonDocument>(command, cancellationToken: cancellationToken);
    }
}
