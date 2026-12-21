using NeuRail.Core.Runs;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;

namespace NeuRail.Engine;

/// <summary>How one widget's execution ended.</summary>
/// <param name="Status">Succeeded, failed or cancelled.</param>
/// <param name="Failure">The event to report when it failed.</param>
/// <param name="Succeeded">The event to report when it succeeded.</param>
/// <param name="Published">The results it published when it succeeded.</param>
/// <param name="Advice">The recommendations after it succeeded.</param>
internal sealed record WidgetOutcome(
    RunStatus Status,
    WidgetFailed? Failure = null,
    WidgetSucceeded? Succeeded = null,
    IReadOnlyList<ResultPublished>? Published = null,
    IReadOnlyList<ValidationIssue>? Advice = null)
{
    /// <summary>An execution that was cancelled.</summary>
    public static WidgetOutcome Cancelled { get; } = new(RunStatus.Cancelled);

    public IReadOnlyList<ResultPublished> Published { get; } = Published ?? [];

    public IReadOnlyList<ValidationIssue> Advice { get; } = Advice ?? [];

    /// <summary>A failure with a message and a recommendation.</summary>
    /// <param name="widget">The widget that failed.</param>
    /// <param name="message">What went wrong.</param>
    /// <param name="recommendation">What to do, or <see langword="null"/>.</param>
    /// <param name="code">The failure's code; a plain widget failure (FCH6012) when <see langword="null"/> (R4.15).</param>
    /// <returns>The outcome.</returns>
    public static WidgetOutcome Failed(AnalyzedWidget widget, string message, string? recommendation, string? code = null) =>
        new(RunStatus.Failed, new WidgetFailed(widget.Id, message, recommendation) { Code = code ?? IssueCodes.WidgetFailure });

    /// <summary>A failure a widget threw, with its secrets redacted and its code checked (DEC-118).</summary>
    /// <param name="widget">The widget that failed.</param>
    /// <param name="exception">What it threw.</param>
    /// <param name="secrets">The run's secrets.</param>
    /// <returns>The outcome.</returns>
    public static WidgetOutcome Failed(AnalyzedWidget widget, WidgetException exception, IReadOnlyCollection<string> secrets) =>
        new(RunStatus.Failed, FailureText.Of(widget.Id, exception, secrets));

    /// <summary>A failure that also raises an error issue with its code, such as a refused reference.</summary>
    /// <param name="widget">The widget that failed.</param>
    /// <param name="code">The issue code.</param>
    /// <param name="message">What went wrong.</param>
    /// <param name="recommendation">What to do, or <see langword="null"/>.</param>
    /// <returns>The outcome.</returns>
    public static WidgetOutcome Refused(AnalyzedWidget widget, string code, string message, string? recommendation) =>
        new(RunStatus.Failed, new WidgetFailed(widget.Id, message, recommendation) { Code = code }, Advice: [ValidationIssue.Error(code, message, recommendation ?? string.Empty)]);
}
