using Microsoft.Extensions.Logging;

namespace NeuRail.TestKit;

/// <summary>A logger that keeps every message in memory, so tests can check what a widget logged.</summary>
public sealed class TestLogger : ILogger
{
    private readonly List<LogEntry> _entries = [];

    /// <summary>The messages logged so far, in order.</summary>
    public IReadOnlyList<LogEntry> Entries => _entries;

    /// <inheritdoc />
    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => EmptyScope.Instance;

    /// <inheritdoc />
    public bool IsEnabled(LogLevel logLevel) => true;

    /// <inheritdoc />
    public void Log<TState>(
        LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        ArgumentNullException.ThrowIfNull(formatter);
        _entries.Add(new LogEntry(logLevel, eventId, formatter(state, exception), exception)
        {
            State = state is IEnumerable<KeyValuePair<string, object?>> values ? [.. values] : [],
        });
    }

    private sealed class EmptyScope : IDisposable
    {
        public static EmptyScope Instance { get; } = new();

        public void Dispose()
        {
            // Scopes aren't recorded.
        }
    }
}
