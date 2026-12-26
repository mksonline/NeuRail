using System.Text.Json;
using NeuRail.Core.Catalog;
using NeuRail.Core.Model;
using NeuRail.Core.Serialization;
using NeuRail.Infrastructure.Data;
using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Api;

/// <summary>
/// The widget types a project uses, for its tile on the Projects page (DEC-029): read from its stored workflows and
/// named from the widget catalog. A workflow with a type the catalog doesn't know is read as the editor opens it, so a
/// widget that became another shows its successor; a type that is still unknown shows its id, and a stored workflow that can't be
/// read adds nothing, so one bad document never breaks the list.
/// </summary>
internal static class ProjectWidgets
{
    /// <summary>Lists the widget types the workflows use, each once: <c>main</c> first, then by workflow id.</summary>
    /// <param name="workflows">A project's workflows.</param>
    /// <param name="catalog">The installation's widget types.</param>
    /// <param name="reading">The migrations a stored workflow opens with, or <see langword="null"/> when it was just written.</param>
    /// <returns>The widget types in the order they first appear.</returns>
    public static IReadOnlyList<ProjectWidgetDto> Of(IEnumerable<ProjectWorkflow> workflows, IWidgetCatalog catalog, WorkflowReading? reading = null)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var widgets = new List<ProjectWidgetDto>();
        foreach (var workflow in workflows.OrderBy(row => row.WorkflowId == WorkflowDocument.MainId ? 0 : 1).ThenBy(row => row.WorkflowId, StringComparer.Ordinal))
        {
            foreach (var type in Upgraded(workflow.Document, TypesIn(workflow.Document), catalog, reading).Where(seen.Add))
            {
                widgets.Add(catalog.TryGetDescriptor(type, out var descriptor) ? new(type, descriptor.Name, descriptor.Icon) : new(type, type, null));
            }
        }

        return widgets;
    }

    /// <summary>Lists the widget types the workflows of a project file use, each once, in the order they first appear.</summary>
    /// <param name="workflows">The workflows, <c>main</c> first.</param>
    /// <param name="catalog">The installation's widget types.</param>
    /// <returns>The widget types.</returns>
    public static IReadOnlyList<ProjectWidgetDto> Of(IEnumerable<WorkflowDocument> workflows, IWidgetCatalog catalog) =>
        [.. workflows.SelectMany(workflow => workflow.Widgets.Select(widget => widget.Type))
            .Distinct(StringComparer.Ordinal)
            .Select(type => catalog.TryGetDescriptor(type, out var descriptor) ? new ProjectWidgetDto(type, descriptor.Name, descriptor.Icon) : new ProjectWidgetDto(type, type, null))];

    private static List<string> Upgraded(string document, List<string> types, IWidgetCatalog catalog, WorkflowReading? reading) =>
        reading is not null && types.Exists(type => !catalog.TryGetDescriptor(type, out _))
        && WorkflowSerializer.Read(document, reading.Options(int.MaxValue)).Workflow is { } workflow
            ? [.. workflow.Widgets.Select(widget => widget.Type)]
            : types;

    /// <summary>The project's workflows by id and name, the main one first; one that can't be read shows its id.</summary>
    /// <param name="workflows">The stored workflows.</param>
    /// <returns>The list the editor picks from.</returns>
    public static IReadOnlyList<ProjectWorkflowDto> Names(IEnumerable<ProjectWorkflow> workflows) =>
        [.. workflows.OrderBy(row => row.WorkflowId == WorkflowDocument.MainId ? 0 : 1).ThenBy(row => row.WorkflowId, StringComparer.Ordinal)
            .Select(row => new ProjectWorkflowDto(row.WorkflowId, NameIn(row.Document) ?? row.WorkflowId))];

    private static string? NameIn(string document)
    {
        try
        {
            using var json = JsonDocument.Parse(document);
            return json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String
                && name.GetString() is { Length: > 0 } text ? text : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // Read in full inside the try, skipping missing parts, so no malformed document can fail later.
    private static List<string> TypesIn(string document)
    {
        try
        {
            return JsonSerializer.Deserialize(document, NeuRailJsonContext.Default.WorkflowDocument)?.Widgets?
                .Select(widget => widget?.Type)
                .OfType<string>()
                .Where(type => type.Length > 0)
                .ToList() ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
