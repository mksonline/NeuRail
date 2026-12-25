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

    /// <summary>
    /// The failure's issue code (R4.15, DEC-118), such as <c>FCH6010</c> from <c>IssueCodes</c> or a package's own
    /// code, so the card, the terminal and the docs name the same problem; <see langword="null"/> for a failure without
    /// one, which the run reports as a plain widget failure (<c>FCH6012</c>). Set it when you throw:
    /// <c>throw new WidgetException(message, recommendation) { Code = IssueCodes.FileLinkBroken }</c>.
    /// </summary>
    public string? Code { get; init; }

    /// <summary>
    /// The id of the widget's own property the failure is about (R7.12, DEC-157), such as <c>condition</c>, so a click
    /// on the failure opens that field; <see langword="null"/> for a failure about no single property, which opens the
    /// widget. The run reports it as <c>WidgetFailed.Property</c> only when it is the id of one of the widget's
    /// properties. Set it when you throw:
    /// <c>throw new WidgetException(message, recommendation) { Property = "condition" }</c>.
    /// </summary>
    public string? Property { get; init; }
}
