using Common.FileStorage;

namespace EventCatalogApi.IntegrationTests.Infrastructure;

public class JournalingFileStorage(IFileStorage inner, List<string> journal) : IFileStorage
{
    public bool FailDeletes { get; set; }

    public Task<string> SaveAsync(Stream content, string fileName, string contentType, CancellationToken ct = default) =>
        inner.SaveAsync(content, fileName, contentType, ct);

    public Task DeleteAsync(string key, CancellationToken ct = default)
    {
        journal.Add("picture deleted");
        return FailDeletes ? throw new IOException("The disk is unavailable.") : inner.DeleteAsync(key, ct);
    }

    public string GetPublicUrl(string key) => inner.GetPublicUrl(key);
}
