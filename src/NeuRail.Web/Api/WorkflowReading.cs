using NeuRail.Core.Model;
using NeuRail.Core.Serialization;
using NeuRail.Infrastructure.Assistants;
using NeuRail.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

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

    /// <summary>
    /// The options of a read that may turn widgets' own model settings into agents (DEC-172): with the project's agents,
    /// so one it has is named again, and with what the workspace's assistants held as saved setups, so a widget that
    /// named an assistant answers as before.
    /// </summary>
    /// <param name="db">The workspace-scoped database.</param>
    /// <param name="agents">The agents of the project the workflow belongs to; none for a project file, which brings its own.</param>
    /// <param name="maxBytes">The largest text to read.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The options.</returns>
    public async Task<ProjectReadOptions> OptionsAsync(NeuRailDbContext db, IReadOnlyList<AgentDefinition>? agents, int maxBytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        var rows = await db.Assistants.AsNoTracking().OrderBy(row => row.Name).ToListAsync(cancellationToken);
        return new ProjectReadOptions
        {
            MaxBytes = maxBytes,
            Migrations = _migrations,
            Agents = agents ?? [],
            SavedSetups = [.. rows.Select(SavedSetup)],
        };
    }

    /// <summary>What an assistant held as its saved setup, as an agent of its name with that assistant.</summary>
    /// <param name="row">The assistant.</param>
    /// <returns>The agent.</returns>
    public static AgentDefinition SavedSetup(Assistant row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var dials = AssistantProvider.ReadDials(row.RoleDials);
        return new AgentDefinition
        {
            Name = row.Name,
            Assistant = row.Name,
            Model = string.IsNullOrWhiteSpace(row.Model) ? null : row.Model,
            Role = string.IsNullOrWhiteSpace(row.Role) ? null : row.Role,
            RoleDials = string.IsNullOrWhiteSpace(row.Role) || dials.Count == 0 ? null : dials,
            Instructions = string.IsNullOrWhiteSpace(row.SystemPrompt) ? null : row.SystemPrompt,
            Temperature = row.Temperature,
            MaxOutputTokens = row.MaxOutputTokens,
        };
    }
}
