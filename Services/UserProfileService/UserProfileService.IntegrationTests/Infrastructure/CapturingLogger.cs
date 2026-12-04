using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace UserProfileService.IntegrationTests.Infrastructure;

public sealed record CapturedLog(
    LogLevel Level, string Message, IReadOnlyDictionary<string, object?> Properties, Exception? Exception);

public sealed class CapturingLogger<T> : ILogger<T>
{
    private readonly ConcurrentQueue<CapturedLog> _entries = new();

    public IReadOnlyCollection<CapturedLog> Entries => _entries.ToArray();

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        var properties = state is IEnumerable<KeyValuePair<string, object?>> pairs
            ? pairs.ToDictionary(pair => pair.Key, pair => pair.Value)
            : new Dictionary<string, object?>();

        _entries.Enqueue(new CapturedLog(logLevel, formatter(state, exception), properties, exception));
    }
}
