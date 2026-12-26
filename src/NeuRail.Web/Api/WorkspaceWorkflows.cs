using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Catalog;
using NeuRail.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Web.Api;

/// <summary>A widget in a saved workflow, as the Tools and Environment pages need it.</summary>
/// <param name="Project">The project's name.</param>
/// <param name="ProjectId">The project.</param>
/// <param name="Workflow">The workflow's name.</param>
/// <param name="Type">The widget's type id.</param>
/// <param name="Tools">The tools it names.</param>
internal sealed record SavedWidget(string Project, Guid ProjectId, string Workflow, string Type, IReadOnlyList<string> Tools);

/// <summary>Reads the widgets of the workspace's saved workflows, for usage lists (section K, R1.54).</summary>
internal static class WorkspaceWorkflows
{
    /// <summary>Every widget of every saved workflow in the caller's workspace; a document that can't be read is skipped.</summary>
    /// <param name="db">The workspace-scoped database.</param>
    /// <param name="catalog">The widget catalog, which knows the properties that name tools.</param>
    /// <param name="cancellationToken">Cancels the queries.</param>
    /// <returns>The widgets.</returns>
    public static async Task<IReadOnlyList<SavedWidget>> WidgetsAsync(NeuRailDbContext db, IWidgetCatalog catalog, CancellationToken cancellationToken)
    {
        var stored = await db.Projects.AsNoTracking().Select(project => new { project.Id, project.Name, project.Configuration }).ToListAsync(cancellationToken);
        var projects = stored.ToDictionary(project => project.Id, project => project.Name);

        // A widget's tools are also those of the agent it names (DEC-172), which the project's Configuration holds.
        var agents = stored.ToDictionary(project => project.Id, project => ProjectConfigurations.Read(project.Configuration)?.Agents);
        var rows = await db.Workflows.AsNoTracking().Select(row => new { row.ProjectId, row.WorkflowId, row.Document }).ToListAsync(cancellationToken);
        var widgets = new List<SavedWidget>();
        foreach (var row in rows)
        {
            try
            {
                using var json = JsonDocument.Parse(row.Document);
                var root = json.RootElement;
                var name = root.TryGetProperty("name", out var named) && named.ValueKind == JsonValueKind.String ? named.GetString()! : row.WorkflowId;
                if (!root.TryGetProperty("widgets", out var list) || list.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (var widget in list.EnumerateArray())
                {
                    if (widget.ValueKind != JsonValueKind.Object || !widget.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String)
                    {
                        continue;
                    }

                    var values = widget.TryGetProperty("properties", out var properties) && properties.ValueKind == JsonValueKind.Object ? JsonObject.Create(properties) : null;
                    IReadOnlyList<string> tools = catalog.TryGetDescriptor(type.GetString()!, out var descriptor)
                        ? [.. descriptor.NamedTools(values, agents.GetValueOrDefault(row.ProjectId)).Select(tool => tool.Name).Concat(LegacyTools(values, descriptor)).Distinct(StringComparer.OrdinalIgnoreCase)]
                        : [];
                    widgets.Add(new SavedWidget(projects.GetValueOrDefault(row.ProjectId, "?"), row.ProjectId, name, type.GetString()!, tools));
                }
            }
            catch (JsonException)
            {
                // Saved documents are checked on save; one that can't be read names nothing.
            }
        }

        return widgets;
    }

    // A workflow stored before agents held the tools (DEC-172) lists them in the widget until it is opened and saved.
    private static IEnumerable<string> LegacyTools(JsonObject? values, Core.Descriptors.WidgetDescriptor descriptor) =>
        values?["tools"] is JsonArray names && descriptor.Properties.All(property => property.Id != "tools")
            ? names.Where(name => name?.GetValueKind() == JsonValueKind.String).Select(name => name!.GetValue<string>()).Where(name => !string.IsNullOrWhiteSpace(name))
            : [];
}
