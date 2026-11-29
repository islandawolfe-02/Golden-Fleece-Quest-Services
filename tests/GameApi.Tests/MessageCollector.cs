using Microsoft.Extensions.Logging;

namespace Academy.Api.Tests;

/// <summary>A log provider for tests: keeps the text of every log line, at any level.</summary>
internal sealed class MessageCollector : ILoggerProvider, ILogger
{
    internal List<string> Messages { get; } = [];

    public ILogger CreateLogger(string categoryName) => this;

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        lock (Messages)
        {
            Messages.Add(formatter(state, exception));
        }
    }

    public void Dispose()
    {
    }
}
