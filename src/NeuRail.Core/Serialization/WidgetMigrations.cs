using NeuRail.Core.Model;
using NeuRail.Core.Validation;

namespace NeuRail.Core.Serialization;

/// <summary>
/// Applies widget migrations to a workflow that was read (DEC-099): each node whose type and version have a migration is
/// upgraded one version at a time until none applies, with one FCH3005 Info per node. A node already at the current
/// version, or of a type without migrations, is left as it is, so applying them twice changes nothing.
/// </summary>
public static class WidgetMigrations
{
    /// <summary>The most versions one node is upgraded through in one read.</summary>
    public const int MaxSteps = 20;

    /// <summary>The most characters of a migration's message an FCH3005 note keeps; a longer one is cut.</summary>
    public const int MaxMessageLength = 300;

    /// <summary>Upgrades the workflow's nodes.</summary>
    /// <param name="workflow">The workflow.</param>
    /// <param name="migrations">The migrations; nothing happens when empty.</param>
    /// <param name="issues">Gets an FCH3005 Info per upgraded node.</param>
    /// <param name="maxWidgets">The most widgets the workflow may hold; a migration that would add more is not applied (a warning says so).</param>
    /// <param name="pathPrefix">Put before each issue's path, such as <c>workflows[0].</c> inside a project file.</param>
    /// <returns>The upgraded workflow, or the same instance when nothing applied.</returns>
    public static WorkflowDocument Apply(WorkflowDocument workflow, IReadOnlyList<IWidgetMigration> migrations, List<ValidationIssue> issues, int maxWidgets = ProjectReadOptions.DefaultMaxWidgetsPerWorkflow, string pathPrefix = "")
    {
        ArgumentNullException.ThrowIfNull(workflow);
        ArgumentNullException.ThrowIfNull(migrations);
        ArgumentNullException.ThrowIfNull(issues);
        if (migrations.Count == 0)
        {
            return workflow;
        }

        foreach (var id in workflow.Widgets.Select(node => node.Id).ToList())
        {
            var messages = new List<string>();
            int? from = null;
            for (var step = 0; step < MaxSteps; step++)
            {
                var node = workflow.Widgets.FirstOrDefault(candidate => candidate.Id == id);
                var migration = node is null ? null : migrations.FirstOrDefault(candidate =>
                    string.Equals(candidate.WidgetType, node.Type, StringComparison.Ordinal) && candidate.FromVersion == node.Version);
                if (migration is null)
                {
                    break;
                }

                from ??= node!.Version;
                var result = migration.Migrate(workflow, node!);
                if (result.Workflow.Widgets.Count > maxWidgets)
                {
                    issues.Add(ValidationIssue.Warning(
                            IssueCodes.WidgetMigrated,
                            $"Widget \"{id}\" is version {node!.Version} and wasn't upgraded: the upgrade adds a widget and the workflow is full.",
                            "Remove a widget, then open the workflow again.")
                        .AtPath($"{pathPrefix}widgets[{IndexOf(workflow, id)}]"));
                    break;
                }

                workflow = WithVersion(result.Workflow, id, migration.FromVersion + 1);
                messages.Add(result.Message.Length <= MaxMessageLength ? result.Message : string.Concat(result.Message.AsSpan(0, MaxMessageLength - 1), "…"));
            }

            if (from is { } older && messages.Count > 0)
            {
                var now = workflow.Widgets.First(candidate => candidate.Id == id).Version;
                issues.Add(ValidationIssue.Info(
                        IssueCodes.WidgetMigrated,
                        $"Widget \"{id}\" was version {older} and is now version {now}. {string.Join(" ", messages)}",
                        "None needed; save or export to keep the new version.")
                    .AtPath($"{pathPrefix}widgets[{IndexOf(workflow, id)}]"));
            }
        }

        return workflow;
    }

    private static int IndexOf(WorkflowDocument workflow, string id) =>
        Math.Max(0, workflow.Widgets.ToList().FindIndex(node => node.Id == id));

    private static WorkflowDocument WithVersion(WorkflowDocument workflow, string id, int version) =>
        workflow.Widgets.Any(node => node.Id == id && node.Version != version)
            ? workflow with { Widgets = [.. workflow.Widgets.Select(node => node.Id == id ? node with { Version = version } : node)] }
            : workflow;
}
