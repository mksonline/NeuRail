using NeuRail.Core.Catalog;
using NeuRail.Core.Descriptors;
using Microsoft.AspNetCore.Http.HttpResults;

namespace NeuRail.Web.Api;

/// <summary>
/// The widget catalog for the editor: <c>/api/v1/widgets</c>. The browser never loads widget assemblies; it renders
/// the panel, node cards and property editors from these descriptors (golden rule 2).
/// </summary>
internal static class WidgetEndpoints
{
    /// <summary>Maps the widget endpoints.</summary>
    /// <param name="api">The <c>/api/v1</c> group.</param>
    public static void MapWidgetEndpoints(this RouteGroupBuilder api) => api.MapGet("/widgets", Get);

    private static Ok<IReadOnlyList<WidgetDescriptor>> Get(IWidgetCatalog catalog) => TypedResults.Ok(catalog.Descriptors);
}
