using NeuRail.Core.Validation;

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
    /// <param name="browser">The browser's checks; each about the widget (<see cref="ValidationIssue.Target"/>).</param>
    /// <param name="server">What the last Check found, for every widget.</param>
    /// <param name="refused">The issues of the last run the server refused, for every widget.</param>
    /// <returns>The widget's issues, errors first, each once.</returns>
    public static IReadOnlyList<ValidationIssue> Merge(
        string widgetId, IEnumerable<ValidationIssue> browser, IEnumerable<ValidationIssue> server, IEnumerable<ValidationIssue> refused)
    {
        ArgumentNullException.ThrowIfNull(browser);
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(refused);
        var issues = server.Where(issue => issue.Target?.WidgetId == widgetId).ToList();
        foreach (var issue in refused.Where(issue => issue.Target?.WidgetId == widgetId).Concat(browser))
        {
            if (!issues.Exists(known => Same(known, issue)))
            {
                issues.Add(issue);
            }
        }

        return [.. issues.OrderBy(issue => Rank(issue.Severity))];
    }

    /// <summary>The highest level among some issues, or <see langword="null"/> for none.</summary>
    /// <param name="issues">The issues.</param>
    /// <returns>Error before warning before info.</returns>
    public static IssueSeverity? Highest(IEnumerable<ValidationIssue> issues)
    {
        ArgumentNullException.ThrowIfNull(issues);
        IssueSeverity? highest = null;
        foreach (var item in issues)
        {
            if (highest is null || Rank(item.Severity) < Rank(highest.Value))
            {
                highest = item.Severity;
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
    public static string? Text(IEnumerable<ValidationIssue> issues, IssueSeverity severity)
    {
        ArgumentNullException.ThrowIfNull(issues);
        var lines = issues.Where(item => item.Severity == severity).Select(item => Text(item)).ToList();
        return lines.Count == 0 ? null : string.Join(" ", lines);
    }

    // The browser and the server run the same rules, so the words settle it. The code on the same property settles the
    // rest: a problem that only the server can word fully, such as a value it couldn't read. The same words on two
    // properties are two issues: each side of a [OneOf] has its own fix.
    private static bool Same(ValidationIssue known, ValidationIssue other) =>
        known.Code == other.Code
        && (known.Target?.Property is { } property && other.Target?.Property is { } otherProperty
            ? property == otherProperty
            : known.Message == other.Message);

    private static int Rank(IssueSeverity severity) => severity switch
    {
        IssueSeverity.Error => 0,
        IssueSeverity.Warning => 1,
        _ => 2,
    };
}
