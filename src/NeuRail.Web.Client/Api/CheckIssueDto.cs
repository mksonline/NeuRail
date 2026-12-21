using NeuRail.Core.Validation;

namespace NeuRail.Web.Client.Api;

/// <summary>One issue Check found.</summary>
/// <param name="WidgetId">The widget it is about, or <see langword="null"/> for the whole workflow.</param>
/// <param name="Issue">The issue.</param>
public sealed record CheckIssueDto(string? WidgetId, ValidationIssue Issue)
{
    /// <summary>The widget's property it is about (R4.13), so it shows under that field; <see langword="null"/> when it is about the widget as a whole.</summary>
    public string? Property { get; init; }

    /// <summary>Places an issue on the widget and property its path points into.</summary>
    /// <param name="workflow">The workflow the issue's path is in.</param>
    /// <param name="issue">The issue.</param>
    /// <returns>The placed issue.</returns>
    public static CheckIssueDto Of(NeuRail.Core.Model.WorkflowDocument workflow, ValidationIssue issue)
    {
        ArgumentNullException.ThrowIfNull(issue);
        var target = IssueTarget.Of(workflow, issue.Path);
        return new CheckIssueDto(target.WidgetId, issue) { Property = target.Property };
    }
}
