using NeuRail.Core.Model;
using NeuRail.Core.Serialization;
using NeuRail.Widgets.Shared;

namespace NeuRail.Widgets.Loaders;

/// <summary>Document Loader becomes a Data Source with the same file, store and path (R9.7); its Documents output keeps its links.</summary>
public sealed class DocumentLoaderMigration : IWidgetMigration
{
    /// <inheritdoc />
    public string WidgetType => "flowchemy.document-loader";

    /// <inheritdoc />
    public int FromVersion => 1;

    /// <inheritdoc />
    public WidgetMigrationResult Migrate(WorkflowDocument workflow, WidgetNode node)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        ArgumentNullException.ThrowIfNull(node);
        return new WidgetMigrationResult(
            workflow.With(workflow.Retyped(node, DataSourceWidget.TypeId, 1, "Document Loader")),
            "Document Loader is now Data Source, with the same files.");
    }
}
