namespace NeuRail.Core.Validation;

/// <summary>
/// One problem found while reading, validating or running a workflow: what happened, where, and what to do next.
/// Codes are listed in <c>docs/WORKFLOW_FORMAT.md</c> §5 and in <see cref="IssueCodes"/>.
/// </summary>
/// <param name="Code">The issue code, for example <c>FCH2002</c>.</param>
/// <param name="Severity">How serious the issue is.</param>
/// <param name="Message">What happened, written for the user.</param>
/// <param name="Recommendation">What the user can do about it, when there is something to do.</param>
public sealed record ValidationIssue(string Code, IssueSeverity Severity, string Message, string? Recommendation = null)
{
    /// <summary>Where the issue is, as a JSON path such as <c>workflows[0].widgets[1].type</c>, when known.</summary>
    public string? Path { get; init; }

    /// <summary>The 1-based line in the source file, when known.</summary>
    public int? Line { get; init; }

    /// <summary>The 1-based column in the source file, when known.</summary>
    public int? Column { get; init; }

    /// <summary>Returns a copy of this issue located at <paramref name="path"/>.</summary>
    /// <param name="path">A JSON path such as <c>workflows[0].widgets[1].type</c>.</param>
    /// <returns>The located issue.</returns>
    public ValidationIssue AtPath(string? path) => this with { Path = path };

    /// <summary>Creates an issue that blocks the import, save or run.</summary>
    /// <param name="code">The issue code.</param>
    /// <param name="message">What happened.</param>
    /// <param name="recommendation">What the user can do about it.</param>
    /// <returns>The new issue.</returns>
    public static ValidationIssue Error(string code, string message, string? recommendation = null) =>
        new(code, IssueSeverity.Error, message, recommendation);

    /// <summary>Creates an issue that is reported but doesn't block.</summary>
    /// <param name="code">The issue code.</param>
    /// <param name="message">What happened.</param>
    /// <param name="recommendation">What the user can do about it.</param>
    /// <returns>The new issue.</returns>
    public static ValidationIssue Warning(string code, string message, string? recommendation = null) =>
        new(code, IssueSeverity.Warning, message, recommendation);

    /// <summary>Creates an informational issue.</summary>
    /// <param name="code">The issue code.</param>
    /// <param name="message">What happened.</param>
    /// <param name="recommendation">What the user can do about it.</param>
    /// <returns>The new issue.</returns>
    public static ValidationIssue Info(string code, string message, string? recommendation = null) =>
        new(code, IssueSeverity.Info, message, recommendation);
}
