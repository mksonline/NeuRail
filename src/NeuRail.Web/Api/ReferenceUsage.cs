using System.Text.Json;
using NeuRail.Core.References;
using NeuRail.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Web.Api;

/// <summary>
/// Which projects use a variable or an API key: the ones whose saved workflows refer to it by name in any text
/// (<see cref="ReferenceSyntax"/>), for the delete confirmations of section K.
/// </summary>
internal static class ReferenceUsage
{
    /// <summary>The names of the workspace's projects whose saved workflows refer to a resource.</summary>
    /// <param name="db">The database, scoped to the caller's workspace.</param>
    /// <param name="syntax">The reference's sign, such as <see cref="ReferenceSyntax.Variable"/>.</param>
    /// <param name="name">The resource's name.</param>
    /// <param name="cancellationToken">Cancels the queries.</param>
    /// <returns>The projects' names in name order.</returns>
    public static async Task<IReadOnlyList<string>> ProjectsAsync(NeuRailDbContext db, ReferenceSyntax syntax, string name, CancellationToken cancellationToken)
    {
        var projectIds = (await db.Workflows.AsNoTracking().Select(workflow => new { workflow.ProjectId, workflow.Document }).ToListAsync(cancellationToken))
            .Where(workflow => RefersTo(workflow.Document, syntax, name))
            .Select(workflow => workflow.ProjectId)
            .ToHashSet();
        var names = await db.Projects.AsNoTracking().Where(project => projectIds.Contains(project.Id)).Select(project => project.Name).ToListAsync(cancellationToken);
        return [.. names.Order(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Whether any text in a stored workflow document refers to a resource.</summary>
    /// <param name="document">The workflow document's JSON.</param>
    /// <param name="syntax">The reference's sign.</param>
    /// <param name="name">The resource's name.</param>
    /// <returns>
    /// <see langword="true"/> when a string value in the document refers to the resource, or when the document has a
    /// reference of this kind but can't be read (not JSON, or deeper than 64 levels): it may refer, and a delete warning
    /// that names one project too many is better than none.
    /// </returns>
    internal static bool RefersTo(string document, ReferenceSyntax syntax, string name)
    {
        // Cheap first: most workflows have no reference at all.
        if (!syntax.HasReferences(document) && !(syntax == ReferenceSyntax.Variable && document.Contains("\"workspace\"", StringComparison.Ordinal)))
        {
            return false;
        }

        try
        {
            using var json = JsonDocument.Parse(document);
            return RefersTo(json.RootElement, syntax, name);
        }
        catch (JsonException)
        {
            return true;
        }
    }

    private static bool RefersTo(JsonElement element, ReferenceSyntax syntax, string name) => element.ValueKind switch
    {
        JsonValueKind.String => syntax.RefersTo(element.GetString()!, name),
        JsonValueKind.Object when syntax == ReferenceSyntax.Variable && TakesFromTheWorkspace(element, name) => true,
        JsonValueKind.Object => element.EnumerateObject().Any(property => RefersTo(property.Value, syntax, name)),
        JsonValueKind.Array => element.EnumerateArray().Any(item => RefersTo(item, syntax, name)),
        _ => false,
    };

    // A row of Variables names the workspace's variable without the sign (R9.9): { "name": "Region", "from": "workspace" }.
    private static bool TakesFromTheWorkspace(JsonElement row, string name) =>
        row.TryGetProperty("from", out var from) && from.ValueKind == JsonValueKind.String && from.ValueEquals("workspace")
        && row.TryGetProperty("name", out var named) && named.ValueKind == JsonValueKind.String && ReferenceNames.Comparer.Equals(named.GetString(), name);
}
