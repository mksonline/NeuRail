using NeuRail.Core.Catalog;
using NeuRail.Core.Data;
using NeuRail.Core.Model;
using NeuRail.Core.Ontology;
using NeuRail.Core.References;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Web.Api;

/// <summary>
/// The sources a widget reads that only its ontology names, as a Data Map's joined table does (R6.13): the project's lists and
/// the label of a Confidential store hold for them as for a source picked in a field.
/// </summary>
internal static class OntologySources
{
    /// <summary>
    /// Finds them. A widget counts when it names an ontology, has no field for a store or credential of its own, and hands on a
    /// table: every source its confirmed things name, also when others are linked into it, so what isn't linked at the run
    /// can't slip by.
    /// </summary>
    /// <param name="workflow">The workflow.</param>
    /// <param name="catalog">The widget catalog.</param>
    /// <param name="db">The workspace-scoped database.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>Each source, with the widget and the path of the property that names the ontology.</returns>
    public static async Task<IReadOnlyList<OntologySourceUse>> FindAsync(WorkflowDocument workflow, IWidgetCatalog catalog, NeuRailDbContext db, CancellationToken cancellationToken)
    {
        var named = new List<(string WidgetId, string Path, string Ontology)>();
        for (var i = 0; i < workflow.Widgets.Count; i++)
        {
            var node = workflow.Widgets[i];
            if (!catalog.TryGetDescriptor(node.Type, out var descriptor)
                || descriptor.Properties.Any(property => property.Editor is Editors.Store or Editors.Credential)
                || !descriptor.Outputs.Any(output => output.DataType == BuiltInDataTypes.Table.Id && workflow.Links.Any(link => link.From == $"{node.Id}.{output.Id}")))
            {
                continue;
            }

            var at = i;
            named.AddRange(descriptor.Properties.Where(property => property.Editor == Editors.Ontology)
                .Select(property => (property.Id, Name: OntologyReference.TryParse(WorkflowReferences.Text(node.Properties?[property.Id])?.Trim(), out var reference) ? reference!.Name : null))
                .Where(found => found.Name is not null)
                .Select(found => (node.Id, $"widgets[{at}].properties.{found.Id}", found.Name!)));
        }

        if (named.Count == 0)
        {
            return [];
        }

        var names = named.Select(each => each.Ontology).Distinct().ToList();
        var rows = await db.Ontologies.AsNoTracking().Where(row => names.Contains(row.Name)).Select(row => new { row.Name, row.Document, row.Format }).ToListAsync(cancellationToken);
        var sources = rows.ToDictionary(row => row.Name, row => SourcesOf(OntologySerializer.Read(row.Document, row.Format).Document), StringComparer.OrdinalIgnoreCase);
        return [.. named.Where(each => sources.ContainsKey(each.Ontology)).SelectMany(each => sources[each.Ontology].Select(source => new OntologySourceUse(each.WidgetId, each.Path, source.Store, source.Credential)))];
    }

    private static List<(string? Store, string? Credential)> SourcesOf(OntologyDocument? document) => document is null ? [] :
    [
        .. document.Classes.Values.Where(thing => thing.IsConfirmed)
            .Select(thing => thing.Annotation(OntologyAnnotations.Source)?.Trim())
            .Where(source => source is { Length: > 0 })
            .SelectMany(IEnumerable<(string? Store, string? Credential)> (source) => ReferenceSyntax.Store.HasReferences(source!)
                ? ReferenceSyntax.Store.ReferencedNames(source!).Select<string, (string?, string?)>(store => (store, null))
                : [(null, source)])
            .Distinct(),
    ];
}

/// <summary>A source a widget reads through its ontology.</summary>
/// <param name="WidgetId">The widget.</param>
/// <param name="Path">The path of the property that names the ontology.</param>
/// <param name="Store">The store; <see langword="null"/> for a database.</param>
/// <param name="Credential">The database's credential; <see langword="null"/> for a store.</param>
internal sealed record OntologySourceUse(string WidgetId, string Path, string? Store, string? Credential);
