using Microsoft.Extensions.Logging;

namespace NeuRail.TestKit;

/// <summary>One message captured by <see cref="TestLogger"/>.</summary>
/// <param name="Level">The log level.</param>
/// <param name="EventId">The event id.</param>
/// <param name="Message">The formatted message.</param>
/// <param name="Exception">The logged exception, if any.</param>
public sealed record LogEntry(LogLevel Level, EventId EventId, string Message, Exception? Exception)
{
    /// <summary>The structured values logged with the message, in order; empty when the state had none.</summary>
    public IReadOnlyList<KeyValuePair<string, object?>> State { get; init; } = [];
}
