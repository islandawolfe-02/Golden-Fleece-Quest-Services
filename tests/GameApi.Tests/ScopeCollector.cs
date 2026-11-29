using Microsoft.Extensions.Logging;

namespace Academy.Api.Tests;

/// <summary>One log line as a test sees it: its category, level, text and every named value of the scopes it was written inside.</summary>
internal sealed record ScopedLine(string Category, LogLevel Level, string Text, IReadOnlyDictionary<string, string> Scope);

/// <summary>
/// A log provider for tests that also keeps the scopes of each line (the values a JSON console prints under "Scopes", for
/// example RequestId and TraceId). When two scopes have the same name, the inner one wins.
/// </summary>
internal sealed class ScopeCollector : ILoggerProvider, ISupportExternalScope
{
    private readonly object padlock = new();
    private readonly List<ScopedLine> lines = [];
    private readonly List<(Func<ScopedLine, bool> Matches, TaskCompletionSource<ScopedLine> Done)> waiting = [];
    private IExternalScopeProvider? scopes;

    /// <summary>A copy of every line kept so far.</summary>
    internal IReadOnlyList<ScopedLine> Lines
    {
        get
        {
            lock (padlock)
            {
                return lines.ToList();
            }
        }
    }

    /// <summary>Forgets the lines kept so far (a test calls this after its set-up, so only the request under test is left).</summary>
    internal void Clear()
    {
        lock (padlock)
        {
            lines.Clear();
        }
    }

    /// <summary>Completes with the first line (already kept, or written later) that matches. The caller adds its own time limit.</summary>
    internal Task<ScopedLine> WaitForAsync(Func<ScopedLine, bool> matches)
    {
        lock (padlock)
        {
            var known = lines.FirstOrDefault(matches);
            if (known is not null)
            {
                return Task.FromResult(known);
            }

            var done = new TaskCompletionSource<ScopedLine>(TaskCreationOptions.RunContinuationsAsynchronously);
            waiting.Add((matches, done));
            return done.Task;
        }
    }

    public void SetScopeProvider(IExternalScopeProvider scopeProvider)
    {
        scopes = scopeProvider;
    }

    public ILogger CreateLogger(string categoryName) => new CategoryLogger(this, categoryName);

    public void Dispose()
    {
    }

    private void Add(string category, LogLevel level, string text)
    {
        var scope = new Dictionary<string, string>();
        scopes?.ForEachScope(AddScopeValues, scope);
        var line = new ScopedLine(category, level, text, scope);
        lock (padlock)
        {
            lines.Add(line);
            foreach (var entry in waiting.ToList())
            {
                if (entry.Matches(line))
                {
                    entry.Done.TrySetResult(line);
                    waiting.Remove(entry);
                }
            }
        }
    }

    // A scope is a list of named values (an object that can be read as name and value pairs); anything else has no names to keep.
    private static void AddScopeValues(object? scope, Dictionary<string, string> values)
    {
        if (scope is IEnumerable<KeyValuePair<string, object?>> pairs)
        {
            foreach (var pair in pairs)
            {
                values[pair.Key] = pair.Value?.ToString() ?? "";
            }
        }
    }

    // One logger per category, so a line knows which part of the system wrote it.
    private sealed class CategoryLogger(ScopeCollector owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => owner.scopes?.Push(state);

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            owner.Add(category, logLevel, formatter(state, exception));
        }
    }
}
