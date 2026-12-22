using NeuRail.Core.Validation;
using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Client.Editor;

/// <summary>
/// One list of a widget's issues for the card, the field and the terminal (R4.13, AR-F13): the browser's own instant
/// checks, the server's Check (which the editor also runs a moment after each edit, <see cref="LiveCheck"/>) and the
/// issues of a run the server refused. A problem shows once: where the server reports what the browser also found
/// (the same code on the same property, or the same code and words on the widget), the server's issue is the one
/// shown, with its code and advice in Check's words.
/// </summary>
public static class EditorIssues
{
    /// <summary>Merges the three sources of one widget's issues.</summary>
    /// <param name="widgetId">The widget.</param>
    /// <param name="browser">The browser's checks; a property's issue has the property's id as its path.</param>
    /// <param name="server">What the last Check found, for every widget.</param>
    /// <param name="refused">The issues of the last run the server refused, for every widget.</param>
    /// <returns>The widget's issues, errors first, each once.</returns>
    public static IReadOnlyList<CheckIssueDto> Merge(
        string widgetId, IEnumerable<ValidationIssue> browser, IEnumerable<CheckIssueDto> server, IEnumerable<RunIssue> refused)
    {
        ArgumentNullException.ThrowIfNull(browser);
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(refused);
        var issues = server.Where(item => item.WidgetId == widgetId).ToList();
        foreach (var item in refused.Where(item => item.WidgetId == widgetId))
        {
            var placed = new CheckIssueDto(widgetId, item.Issue) { Property = item.Property };
            if (!issues.Exists(known => Same(known, placed)))
            {
                issues.Add(placed);
            }
        }

        foreach (var issue in browser)
        {
            var placed = new CheckIssueDto(widgetId, issue) { Property = issue.Path };
            if (!issues.Exists(known => Same(known, placed)))
            {
                issues.Add(placed);
            }
        }

        return [.. issues.OrderBy(item => Rank(item.Issue.Severity))];
    }

    /// <summary>The highest level among some issues, or <see langword="null"/> for none.</summary>
    /// <param name="issues">The issues.</param>
    /// <returns>Error before warning before info.</returns>
    public static IssueSeverity? Highest(IEnumerable<CheckIssueDto> issues)
    {
        ArgumentNullException.ThrowIfNull(issues);
        IssueSeverity? highest = null;
        foreach (var item in issues)
        {
            if (highest is null || Rank(item.Issue.Severity) < Rank(highest.Value))
            {
                highest = item.Issue.Severity;
            }
        }

        return highest;
    }

    /// <summary>An issue in one line, the same on the card, the field and the terminal: the message, the advice and the code.</summary>
    /// <param name="issue">The issue.</param>
    /// <returns>Such as <c>"Model" is required. Set it in the widget. (FCH3004)</c>.</returns>
    public static string Text(ValidationIssue issue)
    {
        ArgumentNullException.ThrowIfNull(issue);
        var advice = string.IsNullOrWhiteSpace(issue.Recommendation) ? string.Empty : " " + issue.Recommendation.Trim();
        return $"{issue.Message}{advice} ({issue.Code})";
    }

    /// <summary>Several issues of one level in one text, for a field's helper line or a badge's tooltip.</summary>
    /// <param name="issues">The issues.</param>
    /// <param name="severity">The level to keep.</param>
    /// <returns>The text, or <see langword="null"/> when no issue has that level.</returns>
    public static string? Text(IEnumerable<CheckIssueDto> issues, IssueSeverity severity)
    {
        ArgumentNullException.ThrowIfNull(issues);
        var lines = issues.Where(item => item.Issue.Severity == severity).Select(item => Text(item.Issue)).ToList();
        return lines.Count == 0 ? null : string.Join(" ", lines);
    }

    // The server's rules and the browser's give required properties, ranges and unlinked inputs the same words, so the
    // words settle those; for the rest the code on the same property names the same problem in two wordings.
    private static bool Same(CheckIssueDto known, CheckIssueDto other) =>
        known.Issue.Code == other.Issue.Code
        && (known.Issue.Message == other.Issue.Message || (known.Property is not null && known.Property == other.Property));

    private static int Rank(IssueSeverity severity) => severity switch
    {
        IssueSeverity.Error => 0,
        IssueSeverity.Warning => 1,
        _ => 2,
    };
}
