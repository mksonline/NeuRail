using System.Text.Json;
using Flowchemy.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Flowchemy.Web.Api;

/// <summary>A widget in a saved workflow, as the Tools and Environment pages need it.</summary>
/// <param name="Project">The project's name.</param>
/// <param name="ProjectId">The project.</param>
/// <param name="Workflow">The workflow's name.</param>
/// <param name="Type">The widget's type id.</param>
/// <param name="Tool">Its <c>tool</c> property, for Run Tool.</param>
internal sealed record SavedWidget(string Project, Guid ProjectId, string Workflow, string Type, string? Tool);

/// <summary>Reads the widgets of the workspace's saved workflows, for usage lists (section K, R1.54).</summary>
internal static class WorkspaceWorkflows
{
    /// <summary>Every widget of every saved workflow in the caller's workspace; a document that can't be read is skipped.</summary>
    /// <param name="db">The workspace-scoped database.</param>
    /// <param name="cancellationToken">Cancels the queries.</param>
    /// <returns>The widgets.</returns>
    public static async Task<IReadOnlyList<SavedWidget>> WidgetsAsync(FlowchemyDbContext db, CancellationToken cancellationToken)
    {
        var projects = await db.Projects.AsNoTracking().ToDictionaryAsync(project => project.Id, project => project.Name, cancellationToken);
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

                    var tool = widget.TryGetProperty("properties", out var properties) && properties.ValueKind == JsonValueKind.Object
                        && properties.TryGetProperty("tool", out var toolName) && toolName.ValueKind == JsonValueKind.String
                            ? toolName.GetString()
                            : null;
                    widgets.Add(new SavedWidget(projects.GetValueOrDefault(row.ProjectId, "?"), row.ProjectId, name, type.GetString()!, tool));
                }
            }
            catch (JsonException)
            {
                // Saved documents are checked on save; one that can't be read names nothing.
            }
        }

        return widgets;
    }
}
