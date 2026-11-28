using Microsoft.Extensions.Logging;

namespace Academy.Api.Tests;

/// <summary>A logger for tests: keeps every entry (level, text and the named values) so a test can look at them.</summary>
internal sealed class CapturingLogger<T> : ILogger<T>
{
    internal List<LogEntry> Entries { get; } = [];

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        var values = new Dictionary<string, object?>();
        if (state is IEnumerable<KeyValuePair<string, object?>> pairs)
        {
            foreach (var pair in pairs)
            {
                values[pair.Key] = pair.Value;
            }
        }

        Entries.Add(new LogEntry(logLevel, formatter(state, exception), values));
    }

    internal sealed record LogEntry(LogLevel Level, string Message, IReadOnlyDictionary<string, object?> Values);
}
