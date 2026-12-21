using NeuRail.Core.Model;

namespace NeuRail.Core.Serialization;

/// <summary>
/// Upgrades a widget node of an older version to the next one when a workflow is read (<c>docs/WORKFLOW_FORMAT.md</c>
/// §6, DEC-099). It sees the whole workflow, so it can move links and add the node that takes over a removed setting,
/// such as a Save to Store step for a file widget's old Store and Save as. Register implementations with
/// <c>AddWidgetMigration</c>; readers apply them through <see cref="ProjectReadOptions.Migrations"/>.
/// </summary>
public interface IWidgetMigration
{
    /// <summary>The widget type id it upgrades, such as <c>flowchemy.presentation</c>.</summary>
    string WidgetType { get; }

    /// <summary>The version it upgrades from; the node leaves at <c>FromVersion + 1</c>.</summary>
    int FromVersion { get; }

    /// <summary>Upgrades one node.</summary>
    /// <param name="workflow">The workflow as it stands, with the node at <see cref="FromVersion"/>.</param>
    /// <param name="node">The node to upgrade.</param>
    /// <returns>The workflow with the node upgraded (its version is set to the next one if the migration didn't), and what changed, for people.</returns>
    WidgetMigrationResult Migrate(WorkflowDocument workflow, WidgetNode node);
}

/// <summary>What a migration did.</summary>
/// <param name="Workflow">The workflow after the migration.</param>
/// <param name="Message">What changed, for the FCH3005 issue, such as "Its Store and Save as moved to a new Save to Store step."</param>
public sealed record WidgetMigrationResult(WorkflowDocument Workflow, string Message);
