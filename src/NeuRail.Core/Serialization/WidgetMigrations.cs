using System.Text.Json;
using NeuRail.Core.Model;
using NeuRail.Core.Validation;

namespace NeuRail.Core.Serialization;

/// <summary>
/// Applies widget migrations to a workflow that was read (DEC-099): each node whose type and version have a migration is
/// upgraded one version at a time until none applies, with one FCH3005 Info per node. A migration may give the node another
/// type, whose migrations then apply, or remove it (DEC-160). A node already at the current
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
    public static WorkflowDocument Apply(WorkflowDocument workflow, IReadOnlyList<IWidgetMigration> migrations, List<ValidationIssue> issues, int maxWidgets = ProjectReadOptions.DefaultMaxWidgetsPerWorkflow, string pathPrefix = "") =>
        Apply(workflow, migrations, issues, new MigrationContext(), maxWidgets, pathPrefix);

    /// <summary>Upgrades the workflow's nodes with what the read knows of the project (DEC-172).</summary>
    /// <param name="workflow">The workflow.</param>
    /// <param name="migrations">The migrations; nothing happens when empty.</param>
    /// <param name="issues">Gets an FCH3005 Info per upgraded node.</param>
    /// <param name="context">The project's agents and the assistants' saved setups; it gets the agents the upgrades make.</param>
    /// <param name="maxWidgets">The most widgets the workflow may hold; a migration that would add more is not applied (a warning says so).</param>
    /// <param name="pathPrefix">Put before each issue's path, such as <c>workflows[0].</c> inside a project file.</param>
    /// <returns>The upgraded workflow, or the same instance when nothing applied.</returns>
    public static WorkflowDocument Apply(
        WorkflowDocument workflow, IReadOnlyList<IWidgetMigration> migrations, List<ValidationIssue> issues, MigrationContext context, int maxWidgets = ProjectReadOptions.DefaultMaxWidgetsPerWorkflow, string pathPrefix = "")
    {
        ArgumentNullException.ThrowIfNull(workflow);
        ArgumentNullException.ThrowIfNull(migrations);
        ArgumentNullException.ThrowIfNull(issues);
        ArgumentNullException.ThrowIfNull(context);
        if (migrations.Count == 0)
        {
            return workflow;
        }

        // Each note with the widget it is shown at; the paths come last, since a removal moves the widgets after it.
        var notes = new List<(ValidationIssue Issue, string? At)>();
        var ordered = workflow.Widgets.OrderBy(node => migrations.Any(migration =>
            migration.AfterOthers && migration.WidgetType == node.Type && migration.FromVersion == node.Version));
        foreach (var id in ordered.Select(node => node.Id).ToList())
        {
            var messages = new List<string>();
            WidgetNode? before = null;
            string? takenOverBy = null;
            for (var step = 0; step < MaxSteps; step++)
            {
                var node = workflow.Widgets.FirstOrDefault(candidate => candidate.Id == id);
                var migration = node is null ? null : migrations.FirstOrDefault(candidate =>
                    string.Equals(candidate.WidgetType, node.Type, StringComparison.Ordinal) && candidate.FromVersion == node.Version);
                if (migration is null)
                {
                    break;
                }

                before ??= node;
                if (TryMigrate(migration, workflow, node!, context) is not { } result)
                {
                    notes.Add((ValidationIssue.Warning(
                        IssueCodes.WidgetMigrated,
                        $"Widget \"{id}\" is version {node!.Version} and couldn't be upgraded: something in it isn't as its version writes it.",
                        "Correct the widget in the file, or remove it and add the new one."), id));
                    break;
                }

                if (result.Workflow.Widgets.Count > maxWidgets)
                {
                    notes.Add((ValidationIssue.Warning(
                        IssueCodes.WidgetMigrated,
                        $"Widget \"{id}\" is version {node!.Version} and wasn't upgraded: the upgrade adds a widget and the workflow is full.",
                        "Remove a widget, then open the workflow again."), id));
                    break;
                }

                // A node that got another type has the version the migration gave it: the new type counts its own.
                workflow = WithVersion(result.Workflow, node!, migration.FromVersion + 1);
                takenOverBy = result.TakenOverBy;
                messages.Add(result.Message.Length <= MaxMessageLength ? result.Message : string.Concat(result.Message.AsSpan(0, MaxMessageLength - 1), "…"));
            }

            if (before is null || messages.Count == 0)
            {
                continue;
            }

            var now = workflow.Widgets.FirstOrDefault(candidate => candidate.Id == id);
            var what = now is null
                ? $"Widget \"{Name(before)}\" isn't needed any more and was removed."
                : now.Type != before.Type
                    ? $"Widget \"{Name(before)}\" ({before.Type}) is now {now.Type}, version {now.Version}."
                    : $"Widget \"{id}\" was version {before.Version} and is now version {now.Version}.";
            notes.Add((ValidationIssue.Info(
                IssueCodes.WidgetMigrated, $"{what} {string.Join(" ", messages)}", "None needed; save or export to keep the new version."), now?.Id ?? takenOverBy));
        }

        issues.AddRange(notes.Select(note => IndexOf(workflow, note.At) is >= 0 and var index ? note.Issue.AtPath($"{pathPrefix}widgets[{index}]") : note.Issue));
        return workflow;
    }

    // A stored or imported node can hold anything; what a migration can't handle stays as it was, and the workflow opens.
    private static WidgetMigrationResult? TryMigrate(IWidgetMigration migration, WorkflowDocument workflow, WidgetNode node, MigrationContext context)
    {
        try
        {
            return migration.Migrate(workflow, node, context);
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or FormatException or JsonException or KeyNotFoundException or NullReferenceException or InvalidCastException or IndexOutOfRangeException or TimeoutException)
        {
            return null;
        }
    }

    private static int IndexOf(WorkflowDocument workflow, string? id) => workflow.Widgets.ToList().FindIndex(node => node.Id == id);

    private static string Name(WidgetNode node) => string.IsNullOrWhiteSpace(node.Label) ? node.Id : node.Label;

    private static WorkflowDocument WithVersion(WorkflowDocument workflow, WidgetNode before, int version) =>
        workflow.Widgets.Any(node => node.Id == before.Id && node.Type == before.Type && node.Version != version)
            ? workflow with { Widgets = [.. workflow.Widgets.Select(node => node.Id == before.Id ? node with { Version = version } : node)] }
            : workflow;
}
