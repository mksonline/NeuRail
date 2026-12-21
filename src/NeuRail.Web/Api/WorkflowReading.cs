using NeuRail.Core.Serialization;

namespace NeuRail.Web.Api;

/// <summary>
/// Read options that carry the registered widget migrations (DEC-099), so a stored or imported workflow with older
/// widgets opens upgraded, each upgrade reported as FCH3005.
/// </summary>
/// <param name="migrations">The migrations the widget assemblies registered.</param>
public sealed class WorkflowReading(IEnumerable<IWidgetMigration> migrations)
{
    private readonly IReadOnlyList<IWidgetMigration> _migrations = [.. migrations];

    /// <summary>The migrations, in registration order.</summary>
    public IReadOnlyList<IWidgetMigration> Migrations => _migrations;

    /// <summary>Read options with the migrations.</summary>
    /// <param name="maxBytes">The largest document read, in bytes.</param>
    /// <returns>The options.</returns>
    public ProjectReadOptions Options(int maxBytes = ProjectReadOptions.DefaultMaxBytes) => new() { MaxBytes = maxBytes, Migrations = _migrations };
}
