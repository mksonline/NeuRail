using System.Text.Json.Serialization;
using NeuRail.Core.Model;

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

    /// <summary>What the issue is about, by the ids on the canvas (R7.12); <see langword="null"/> for the workflow as a whole.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IssueTarget? Target { get; init; }

    /// <summary>What one click can do about it (R7.16); <see langword="null"/> when that takes the user's own decision.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IssueFix? Fix { get; init; }

    /// <summary>Returns a copy of this issue about a widget.</summary>
    /// <param name="widgetId">The widget's id; <see langword="null"/> for the workflow as a whole.</param>
    /// <param name="property">The widget's property, by id.</param>
    /// <returns>The issue with its <see cref="Target"/>.</returns>
    public ValidationIssue On(string? widgetId, string? property = null) =>
        (this with { Target = widgetId is null ? null : new IssueTarget { WidgetId = widgetId, Property = property } }).WithFixPlaced();

    /// <summary>Returns a copy of this issue with the target its <see cref="Path"/> points at, unless it has one already.</summary>
    /// <param name="workflow">The workflow the path is in.</param>
    /// <returns>The issue.</returns>
    public ValidationIssue In(WorkflowDocument workflow) => Target is null ? (this with { Target = IssueTarget.Of(workflow, Path) }).WithFixPlaced() : this;

    // A rule finds the fix before anyone knows the widget's id; without a widget there is nothing to press.
    private ValidationIssue WithFixPlaced() =>
        Fix is not { WidgetId.Length: 0 } fix ? this : this with { Fix = Target?.WidgetId is { } id ? fix with { WidgetId = id } : null };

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
