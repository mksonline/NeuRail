using NeuRail.Core.Model;

namespace NeuRail.Core.Serialization;

/// <summary>
/// Upgrades a widget node of an older version to the next one when a workflow is read (<c>docs/WORKFLOW_FORMAT.md</c>
/// §6, DEC-099). It sees the whole workflow, so it can move links and add the node that takes over a removed setting,
/// such as a Save to Store step for a file widget's old Store and Save as. It may also remove the node, or give it another
/// type and version (DEC-160): the migrations of the new type then go on from there. Register implementations with
/// <c>AddWidgetMigration</c>; readers apply them through <see cref="ProjectReadOptions.Migrations"/>.
/// </summary>
public interface IWidgetMigration
{
    /// <summary>The widget type id it upgrades, such as <c>flowchemy.presentation</c>.</summary>
    string WidgetType { get; }

    /// <summary>The version it upgrades from; a node that keeps its type leaves at <c>FromVersion + 1</c>.</summary>
    int FromVersion { get; }

    /// <summary>
    /// Whether it waits until the workflow's other widgets are upgraded. One that hands something to another widget's
    /// output must: that widget's own upgrade may give the output another name.
    /// </summary>
    bool AfterOthers => false;

    /// <summary>Upgrades one node.</summary>
    /// <param name="workflow">The workflow as it stands, with the node at <see cref="FromVersion"/>.</param>
    /// <param name="node">The node to upgrade.</param>
    /// <returns>The workflow with the node upgraded (its version is set to the next one if the migration didn't), given another type, or gone, and what changed, for people.</returns>
    WidgetMigrationResult Migrate(WorkflowDocument workflow, WidgetNode node);

    /// <summary>
    /// Upgrades one node with what the read knows of the project (DEC-172): a migration that turns a widget's own model
    /// settings into an agent of the project overrides this one and asks <see cref="MigrationContext.Adopt"/> for the
    /// agent. By default it is <see cref="Migrate(WorkflowDocument, WidgetNode)"/>.
    /// </summary>
    /// <param name="workflow">The workflow as it stands, with the node at <see cref="FromVersion"/>.</param>
    /// <param name="node">The node to upgrade.</param>
    /// <param name="context">The project's agents and the assistants' saved setups, as far as the read knows them.</param>
    /// <returns>As <see cref="Migrate(WorkflowDocument, WidgetNode)"/>.</returns>
    WidgetMigrationResult Migrate(WorkflowDocument workflow, WidgetNode node, MigrationContext context) => Migrate(workflow, node);
}

/// <summary>What a migration did.</summary>
/// <param name="Workflow">The workflow after the migration.</param>
/// <param name="Message">What changed, for the FCH3005 issue, such as "Its Store and Save as moved to a new Save to Store step."</param>
public sealed record WidgetMigrationResult(WorkflowDocument Workflow, string Message)
{
    /// <summary>The widget that took over from a node the migration removed, so the note is shown there; <see langword="null"/> for none.</summary>
    public string? TakenOverBy { get; init; }
}
