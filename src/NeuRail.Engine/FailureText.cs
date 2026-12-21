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
    /// <param name="widgetId">The widget that failed.</param>
    /// <param name="exception">What it threw.</param>
    /// <param name="secrets">The run's secrets.</param>
    /// <returns>The event, safe to show and to store.</returns>
    public static WidgetFailed Of(string widgetId, WidgetException exception, IReadOnlyCollection<string> secrets) =>
        new(widgetId, SecretText.Redact(exception.Message, secrets), exception.Recommendation is null ? null : SecretText.Redact(exception.Recommendation, secrets))
        {
            Code = Code(exception.Code, secrets),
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

    private static bool IsClean(string code, IReadOnlyCollection<string> secrets) =>
        code.Length is > 0 and <= MaxCodeLength
        && code.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '-' or '_')
        && string.Equals(SecretText.Redact(code, secrets), code, StringComparison.Ordinal);
}
