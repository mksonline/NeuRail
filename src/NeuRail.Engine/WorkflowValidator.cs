using NeuRail.Core.Catalog;
using NeuRail.Core.Model;
using NeuRail.Core.Validation;

namespace NeuRail.Engine;

/// <summary>
/// Checks a workflow against the widget catalog: widget types and properties (FCH3001 to FCH3006) and the graph
/// (FCH4001 to FCH4006), plus the structural checks a run depends on (FCH2002, FCH2004, FCH2005). Import, the editor's
/// Validate button and runs use the same checks (<c>docs/WORKFLOW_FORMAT.md</c> §4).
/// </summary>
public sealed class WorkflowValidator
{
    private readonly IWidgetCatalog _catalog;

    /// <summary>Creates a validator.</summary>
    /// <param name="catalog">The widget types workflows may use.</param>
    public WorkflowValidator(IWidgetCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        _catalog = catalog;
    }

    /// <summary>
    /// Checks a workflow. An unlinked required input (FCH4006) is a warning here and an error when the workflow runs. One
    /// cycle is reported at a time (FCH4005).
    /// </summary>
    /// <param name="workflow">The workflow to check.</param>
    /// <returns>
    /// Every issue found. Paths are relative to the workflow, for example <c>widgets[1].properties.template</c> or
    /// <c>links[0].to</c>; prefix them with <c>workflows[i].</c> to locate them in a project file.
    /// </returns>
    public IReadOnlyList<ValidationIssue> Validate(WorkflowDocument workflow)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        return WorkflowAnalysis.Create(workflow, _catalog).Issues;
    }
}
