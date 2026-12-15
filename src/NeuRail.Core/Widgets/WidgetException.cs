namespace NeuRail.Core.Widgets;

/// <summary>
/// An expected, user-fixable widget failure: the message says what happened and the recommendation what to do next.
/// <see cref="WidgetBase"/> also wraps unexpected exceptions in one, keeping the details in the server log.
/// </summary>
public sealed class WidgetException : Exception
{
    /// <summary>Creates a widget failure.</summary>
    /// <param name="message">What happened, written for the user.</param>
    /// <param name="recommendation">What the user can do about it.</param>
    public WidgetException(string message, string? recommendation = null)
        : base(message) => Recommendation = recommendation;

    /// <summary>Creates a widget failure caused by another exception.</summary>
    /// <param name="message">What happened, written for the user.</param>
    /// <param name="recommendation">What the user can do about it.</param>
    /// <param name="innerException">The cause; it is logged, never shown to the user.</param>
    public WidgetException(string message, string? recommendation, Exception? innerException)
        : base(message, innerException) => Recommendation = recommendation;

    /// <summary>What the user can do about the failure, when there is something to do.</summary>
    public string? Recommendation { get; }
}
