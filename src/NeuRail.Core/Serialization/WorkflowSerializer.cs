using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using NeuRail.Core.Model;
using NeuRail.Core.Validation;

namespace NeuRail.Core.Serialization;

/// <summary>
/// Reads and writes a single workflow in the same canonical form and with the same checks as a workflow inside a
/// project file (<see cref="ProjectSerializer"/>). Storage keeps each workflow as this text (DEC-006).
/// </summary>
public static class WorkflowSerializer
{
    private static readonly JsonTypeInfo<WorkflowDocument> WriteTypeInfo = JsonReading.CanonicalTypeInfo<WorkflowDocument>();

    /// <summary>
    /// Writes <paramref name="workflow"/> in the canonical form of <see cref="ProjectSerializer.Write"/>: two-space
    /// indentation, <c>\n</c> line endings, a final newline, fields in format order and no <see langword="null"/>
    /// values. Reading the result and writing it again gives the same text.
    /// </summary>
    /// <param name="workflow">The workflow to write.</param>
    /// <returns>The workflow's text.</returns>
    public static string Write(WorkflowDocument workflow)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        return JsonSerializer.Serialize(workflow, WriteTypeInfo) + "\n";
    }

    /// <summary>
    /// Reads a workflow with the checks a workflow gets inside a project file: size and nesting limits, syntax, required
    /// fields, JSON types, ids, duplicate ids, links and named inputs. Issue paths start at the workflow, for example
    /// <c>widgets[0].id</c>.
    /// </summary>
    /// <param name="json">The workflow's text.</param>
    /// <param name="options">Limits to apply; <see cref="ProjectReadOptions.Default"/> when <see langword="null"/>.</param>
    /// <returns>The workflow when the text has no errors, and every issue found.</returns>
    public static WorkflowReadResult Read(string json, ProjectReadOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(json);
        var issues = new List<ValidationIssue>();
        options ??= ProjectReadOptions.Default;
        if (!JsonReading.TryParse(json, options, issues, out var root))
        {
            return new WorkflowReadResult(null, issues);
        }

        ProjectStructureValidator.ValidateWorkflowDocument(root, issues, options);
        options.CapIssues(issues);
        if (issues.Exists(issue => issue.Severity == IssueSeverity.Error))
        {
            return new WorkflowReadResult(null, issues);
        }

        var workflow = root!.Deserialize(NeuRailJsonContext.Default.WorkflowDocument)!;
        var context = new MigrationContext(options.Agents, options.SavedSetups);
        workflow = WidgetMigrations.Apply(workflow, options.Migrations, issues, context, options.MaxWidgetsPerWorkflow);
        options.CapIssues(issues);
        return new WorkflowReadResult(workflow, issues) { Agents = context.Made };
    }
}
