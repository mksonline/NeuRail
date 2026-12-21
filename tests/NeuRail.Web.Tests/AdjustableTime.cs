namespace NeuRail.Web.Tests;

/// <summary>A clock a test moves by hand; timers still run on the system clock.</summary>
/// <param name="start">The time it starts at.</param>
public sealed class AdjustableTime(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;

    /// <inheritdoc />
    public override DateTimeOffset GetUtcNow() => _now;

    /// <summary>Moves the clock forward.</summary>
    /// <param name="by">How far.</param>
    public void Advance(TimeSpan by) => _now += by;
}
