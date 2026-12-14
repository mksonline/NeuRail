using NeuRail.Core.Catalog;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Readiness;
using NeuRail.Infrastructure.Tools;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Hosting;
using NeuRail.Widgets.Tools;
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
        var widgets = await WorkspaceWorkflows.WidgetsAsync(db, cancellationToken);
        var tools = await db.Tools.AsNoTracking().Select(tool => new { tool.Name, tool.Language, tool.AllowNetwork }).ToListAsync(cancellationToken);
        var components = found.Select(status =>
        {
            var id = status.Component.Id;
            var declaring = catalog.Descriptors.Where(descriptor => descriptor.Requirements.Any(requirement => requirement.Component == id)).ToList();
            var types = declaring.Select(descriptor => descriptor.TypeId).ToHashSet(StringComparer.Ordinal);
            var names = declaring.Select(descriptor => descriptor.Name).ToList();

            // Run Tool depends on an interpreter, or on network isolation, through the tool it names.
            bool UsesTool(SavedWidget widget) => widget.Tool is { } toolName && tools.FirstOrDefault(tool => string.Equals(tool.Name, toolName, StringComparison.OrdinalIgnoreCase)) is { } tool
                && id switch
                {
                    EnvironmentDetector.Python => tool.Language == Infrastructure.Data.ToolLanguage.Python,
                    EnvironmentDetector.PowerShell => tool.Language == Infrastructure.Data.ToolLanguage.PowerShell,
                    EnvironmentDetector.NetworkIsolation => !tool.AllowNetwork,
                    _ => false,
                };
            if (id is EnvironmentDetector.Python or EnvironmentDetector.PowerShell or EnvironmentDetector.NetworkIsolation)
            {
                names.Add("Run Tool");
            }

            var workflows = widgets
                .Where(widget => types.Contains(widget.Type) || (widget.Type == RunToolWidget.TypeId && UsesTool(widget)))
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
