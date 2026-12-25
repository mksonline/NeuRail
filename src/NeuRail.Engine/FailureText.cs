using NeuRail.Core.Runs;
using NeuRail.Core.Security;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;

namespace NeuRail.Engine;

/// <summary>
/// What a widget's failure may show (DEC-118, <c>docs/SECURITY.md</c> § Secrets): its message and recommendation with
/// the run's secrets redacted, and its code only when it has the shape of a code.
/// </summary>
internal static class FailureText
{
    /// <summary>The longest code a failure or a reported issue may carry.</summary>
    public const int MaxCodeLength = 32;

    /// <summary>The event for a failure a widget threw.</summary>
    /// <param name="widget">The widget that failed.</param>
    /// <param name="exception">What it threw.</param>
    /// <param name="secrets">The run's secrets.</param>
    /// <returns>The event, safe to show and to store.</returns>
    public static WidgetFailed Of(AnalyzedWidget widget, WidgetException exception, IReadOnlyCollection<string> secrets) =>
        new(widget.Id, SecretText.Redact(exception.Message, secrets), exception.Recommendation is null ? null : SecretText.Redact(exception.Recommendation, secrets))
        {
            Code = Code(exception.Code, secrets),
            Property = Property(widget, exception),
        };

    /// <summary>
    /// A widget's code as it may be shown: at most <see cref="MaxCodeLength"/> letters, digits, dots, dashes and
    /// underscores that hold no secret. Anything else, such as a code built from data, reads as a plain widget failure.
    /// </summary>
    /// <param name="code">The code the widget gave, or <see langword="null"/>.</param>
    /// <param name="secrets">The run's secrets.</param>
    /// <returns>The code, or FCH6012.</returns>
    public static string Code(string? code, IReadOnlyCollection<string> secrets) =>
        code is not null && IsClean(code, secrets) ? code : IssueCodes.WidgetFailure;

    // The check a widget starts with names the property (WidgetBase, DEC-149), and so may the widget itself for a failure
    // it finds while it works (DEC-157). Only the id of one of the widget's own properties is taken, so nothing else can
    // come through.
    private static string? Property(AnalyzedWidget widget, WidgetException exception) =>
        exception.Property is { } id && widget.Descriptor.Properties.Any(property => property.Id == id) ? id : null;

    private static bool IsClean(string code, IReadOnlyCollection<string> secrets) =>
        code.Length is > 0 and <= MaxCodeLength
        && code.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '-' or '_')
        && string.Equals(SecretText.Redact(code, secrets), code, StringComparison.Ordinal);
}
