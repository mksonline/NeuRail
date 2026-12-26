using NeuRail.Core.Model;
using NeuRail.Core.Validation;

namespace NeuRail.Core.Serialization;

/// <summary>Limits applied when a project file is read (<c>docs/SECURITY.md</c>, input limits).</summary>
public sealed record ProjectReadOptions
{
    /// <summary>The default size limit: 5 MB.</summary>
    public const int DefaultMaxBytes = 5 * 1024 * 1024;

    /// <summary>The maximum nesting depth of a project file.</summary>
    public const int MaxDepth = 64;

    /// <summary>The default for <see cref="MaxWorkflows"/>.</summary>
    public const int DefaultMaxWorkflows = 100;

    /// <summary>The default for <see cref="MaxWidgetsPerWorkflow"/>, which is also the most the editor holds.</summary>
    public const int DefaultMaxWidgetsPerWorkflow = 500;

    /// <summary>The default for <see cref="MaxLinksPerWorkflow"/>.</summary>
    public const int DefaultMaxLinksPerWorkflow = 2000;

    /// <summary>The default for <see cref="MaxFramesPerWorkflow"/>.</summary>
    public const int DefaultMaxFramesPerWorkflow = 50;

    /// <summary>The default for <see cref="MaxIssues"/>.</summary>
    public const int DefaultMaxIssues = 200;

    /// <summary>The options used when none are given.</summary>
    public static ProjectReadOptions Default { get; } = new();

    /// <summary>The largest file accepted, in UTF-8 bytes; larger files are rejected with FCH1004.</summary>
    public int MaxBytes { get; init; } = DefaultMaxBytes;

    /// <summary>The most workflows a project file may hold; more is rejected with FCH1004.</summary>
    public int MaxWorkflows { get; init; } = DefaultMaxWorkflows;

    /// <summary>The most widgets a workflow may hold; more is rejected with FCH1004.</summary>
    public int MaxWidgetsPerWorkflow { get; init; } = DefaultMaxWidgetsPerWorkflow;

    /// <summary>The most links a workflow may hold; more is rejected with FCH1004.</summary>
    public int MaxLinksPerWorkflow { get; init; } = DefaultMaxLinksPerWorkflow;

    /// <summary>The most frames a workflow may hold (DEC-064, DEC-074); more is rejected with FCH1004.</summary>
    public int MaxFramesPerWorkflow { get; init; } = DefaultMaxFramesPerWorkflow;

    /// <summary>
    /// The most issues a read reports; past it, the rest are summed up in one last issue, so a broken file can't produce
    /// an answer of any size.
    /// </summary>
    public int MaxIssues { get; init; } = DefaultMaxIssues;

    /// <summary>
    /// The widget migrations applied after a successful read (DEC-099): older widget nodes are upgraded and each gets an
    /// FCH3005 Info. Empty by default; the server passes its registered migrations.
    /// </summary>
    public IReadOnlyList<IWidgetMigration> Migrations { get; init; } = [];

    /// <summary>
    /// For the read of one workflow: the agents of the project it belongs to (DEC-172), so an upgrade names an agent the
    /// project has instead of making it again. A project file brings its own. Empty by default.
    /// </summary>
    public IReadOnlyList<AgentDefinition> Agents { get; init; } = [];

    /// <summary>
    /// What the workspace's assistants held as saved setups (role, prompt, temperature, reply length) before agents took
    /// that over, each as an agent with the assistant's name: an upgrade copies it into the agent it makes of a widget
    /// that named the assistant (R10.8). Empty by default, as where no assistant is known.
    /// </summary>
    public IReadOnlyList<AgentDefinition> SavedSetups { get; init; } = [];

    /// <summary>
    /// Keeps the first <see cref="MaxIssues"/> issues and sums up the rest in one last issue (FCH1004), an error when any
    /// of them is. The readers apply it to their own issues; a caller that adds more checks applies it to the final list.
    /// </summary>
    /// <param name="issues">The issues found, cut in place.</param>
    public void CapIssues(List<ValidationIssue> issues)
    {
        ArgumentNullException.ThrowIfNull(issues);
        if (issues.Count <= MaxIssues)
        {
            return;
        }

        var rest = issues.GetRange(MaxIssues, issues.Count - MaxIssues);
        issues.RemoveRange(MaxIssues, rest.Count);
        var message = $"There are {rest.Count} more problems, not listed.";
        const string recommendation = "Fix the problems listed, then try again to see the rest.";
        issues.Add(rest.Exists(issue => issue.Severity == IssueSeverity.Error)
            ? ValidationIssue.Error(IssueCodes.TooLargeOrTooDeep, message, recommendation)
            : ValidationIssue.Warning(IssueCodes.TooLargeOrTooDeep, message, recommendation));
    }
}
