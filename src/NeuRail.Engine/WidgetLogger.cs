using System.Collections;
using NeuRail.Core.Security;
using NeuRail.Core.Widgets;
using Microsoft.Extensions.Logging;

namespace NeuRail.Engine;

/// <summary>
/// The logger a widget gets as <c>IWidgetContext.Logger</c> (DEC-106). It writes to the host's logger with the run's
/// known secrets and every secret-looking part replaced by <see cref="SecretText.Mask"/>, and with the run and widget
/// ids as structured values. The widget's own message arguments are not passed on, only the redacted text, so a
/// structured log sink can't read a secret from them. An exception is passed on only when its text holds no secret.
/// </summary>
/// <param name="inner">The host's logger for the widget's type.</param>
/// <param name="secrets">The secrets the run knows, read at each message since references resolve as the run goes.</param>
/// <param name="run">The run, workspace and widget ids.</param>
internal sealed class WidgetLogger(ILogger inner, Func<IReadOnlyCollection<string>> secrets, RunInfo run) : ILogger
{
    /// <inheritdoc />
    /// <remarks>The scope carries the run and widget ids; the widget's own scope state is not passed on.</remarks>
    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => inner.BeginScope(new Entry(run.RunId, run.WidgetId, null));

    /// <inheritdoc />
    public bool IsEnabled(LogLevel logLevel) => inner.IsEnabled(logLevel);

    /// <inheritdoc />
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        ArgumentNullException.ThrowIfNull(formatter);
        if (!inner.IsEnabled(logLevel))
        {
            return;
        }

        var known = secrets();
        var text = SecretText.Redact(formatter(state, exception), known);
        if (exception is not null)
        {
            // An exception whose text holds no secret is logged as it is, stack trace and all. One that does is
            // logged as redacted text, since a log sink would print the object unredacted.
            var details = exception.ToString();
            var redacted = SecretText.Redact(details, known);
            if (!string.Equals(details, redacted, StringComparison.Ordinal))
            {
                text = $"{text}{Environment.NewLine}{redacted}";
                exception = null;
            }
        }

        // The event's number goes through; its name is the widget's text and doesn't.
        inner.Log(logLevel, new EventId(eventId.Id), new Entry(run.RunId, run.WidgetId, text), exception, static (entry, _) => entry.ToString());
    }

    // What the host's logger gets: the ids and the redacted text, and nothing of the widget's own state.
    private sealed class Entry(string runId, string widgetId, string? text) : IReadOnlyList<KeyValuePair<string, object?>>
    {
        public int Count => text is null ? 2 : 3;

        public KeyValuePair<string, object?> this[int index] => index switch
        {
            0 => new("RunId", runId),
            1 => new("WidgetId", widgetId),
            2 when text is not null => new("Message", text),
            _ => throw new ArgumentOutOfRangeException(nameof(index)),
        };

        public IEnumerator<KeyValuePair<string, object?>> GetEnumerator()
        {
            for (var index = 0; index < Count; index++)
            {
                yield return this[index];
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        public override string ToString() => text ?? $"Run {runId}, widget {widgetId}";
    }
}
