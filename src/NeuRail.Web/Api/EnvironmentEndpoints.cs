using NeuRail.Core.Catalog;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Readiness;
using NeuRail.Infrastructure.Tools;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Hosting;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace NeuRail.Web.Api;

/// <summary>
/// The administrator's Environment page: <c>GET /api/v1/environment</c> (R1.54, DEC-051). Each component NeuRail can
/// use, with its detected version, the widgets that declare it and the workflows that depend on it. Never a server path.
/// </summary>
internal static class EnvironmentEndpoints
{
    /// <summary>Maps the environment endpoint.</summary>
    /// <param name="api">The <c>/api/v1</c> group.</param>
    public static void MapEnvironmentEndpoints(this RouteGroupBuilder api) =>
        api.MapGet("/environment", GetAsync).RequireAuthorization(WorkspaceClaimsPrincipalFactory.AdministratorPolicy);

    private static async Task<Ok<EnvironmentDto>> GetAsync(
        bool? refresh, HttpContext context, NeuRailDbContext db, IWidgetCatalog catalog, EnvironmentDetector environment, IOptions<ToolOptions> options,
        CancellationToken cancellationToken)
    {
        var found = await environment.DetectAsync(refresh == true, cancellationToken);
        var widgets = await WorkspaceWorkflows.WidgetsAsync(db, catalog, cancellationToken);
        var tools = await db.Tools.AsNoTracking().Select(tool => new { tool.Name, tool.Language, tool.AllowNetwork }).ToListAsync(cancellationToken);
        var components = found.Select(status =>
        {
            var id = status.Component.Id;
            var declaring = catalog.Descriptors.Where(descriptor => descriptor.Requirements.Any(requirement => requirement.Component == id)).ToList();
            var types = declaring.Select(descriptor => descriptor.TypeId).ToHashSet(StringComparer.Ordinal);
            var names = declaring.Select(descriptor => descriptor.Name).ToList();

            // A widget that names tools depends on an interpreter, or on network isolation, through them.
            bool UsesTool(SavedWidget widget) => widget.Tools.Any(name => tools.FirstOrDefault(tool => string.Equals(tool.Name, name, StringComparison.OrdinalIgnoreCase)) is { } tool
                && id switch
                {
                    EnvironmentDetector.Python => tool.Language == Infrastructure.Data.ToolLanguage.Python,
                    EnvironmentDetector.PowerShell => tool.Language == Infrastructure.Data.ToolLanguage.PowerShell,
                    EnvironmentDetector.NetworkIsolation => !tool.AllowNetwork,
                    _ => false,
                });
            if (id is EnvironmentDetector.Python or EnvironmentDetector.PowerShell or EnvironmentDetector.NetworkIsolation)
            {
                names.AddRange(catalog.Descriptors.Where(descriptor => descriptor.Properties.Any(property => property.Editor is Editors.Tool or Editors.Tools)).Select(descriptor => descriptor.Name));
            }

            var workflows = widgets
                .Where(widget => types.Contains(widget.Type) || UsesTool(widget))
                .Select(widget => $"{widget.Project} / {widget.Workflow}")
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.OrdinalIgnoreCase)
                .ToList();
            return new EnvironmentComponentDto(
                id, status.Component.Name, status.Component.Purpose, status.Component.Install, status.Found, status.Version, status.Command, names, workflows);
        }).ToList();
        return TypedResults.Ok(new EnvironmentDto(EnvironmentDetector.Platform, components, await ToolEndpoints.StatusOfAsync(context, environment, options.Value, cancellationToken)));
    }
}
