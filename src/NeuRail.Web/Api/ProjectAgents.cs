using NeuRail.Core.Catalog;
using NeuRail.Core.Model;
using NeuRail.Core.Serialization;
using NeuRail.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Web.Api;

/// <summary>
/// The agents a request works with (DEC-172): the project's, and the ones an upgrade made of older widgets' own model
/// settings, which are shown when a workflow opens and stored when it is saved (DEC-104). Until that save a run or a
/// check of the opened workflow finds them here, worked out again from the stored workflow, so nothing the browser
/// sends can say what an agent is.
/// </summary>
internal static class ProjectAgents
{
    /// <summary>The project's Configuration with every agent the workflow may name.</summary>
    /// <param name="db">The workspace-scoped database.</param>
    /// <param name="reading">The read that upgrades.</param>
    /// <param name="catalog">The widget catalog, which says which properties name an agent.</param>
    /// <param name="projectId">The project.</param>
    /// <param name="workflow">The workflow as it runs or is checked, already upgraded.</param>
    /// <param name="configuration">The project's stored Configuration.</param>
    /// <param name="made">The agents the upgrade of the sent workflow made.</param>
    /// <param name="cancellationToken">Cancels the queries.</param>
    /// <returns>The Configuration; the stored one itself when nothing is added.</returns>
    public static async Task<ProjectConfiguration?> EffectiveAsync(
        NeuRailDbContext db,
        WorkflowReading reading,
        IWidgetCatalog catalog,
        Guid projectId,
        WorkflowDocument workflow,
        ProjectConfiguration? configuration,
        IReadOnlyList<AgentDefinition> made,
        CancellationToken cancellationToken)
    {
        var agents = Merge(configuration?.Agents, made);
        if (Missing(workflow, catalog, agents).Count > 0)
        {
            agents = Merge(agents, await PendingAsync(db, reading, projectId, workflow.Id, configuration?.Agents, cancellationToken));
        }

        return agents.Count == (configuration?.Agents?.Count ?? 0) ? configuration : (configuration ?? new ProjectConfiguration()) with { Agents = agents };
    }

    /// <summary>The agents the upgrade of the stored workflow makes, which its next save stores.</summary>
    /// <param name="db">The workspace-scoped database.</param>
    /// <param name="reading">The read that upgrades.</param>
    /// <param name="projectId">The project.</param>
    /// <param name="workflowId">The workflow.</param>
    /// <param name="agents">The project's stored agents.</param>
    /// <param name="cancellationToken">Cancels the queries.</param>
    /// <returns>The agents; none when the stored workflow needs no upgrade.</returns>
    public static async Task<IReadOnlyList<AgentDefinition>> PendingAsync(
        NeuRailDbContext db, WorkflowReading reading, Guid projectId, string workflowId, IReadOnlyList<AgentDefinition>? agents, CancellationToken cancellationToken)
    {
        var stored = await WorkflowRows.Of(db, projectId, workflowId).AsNoTracking().Select(row => row.Document).FirstOrDefaultAsync(cancellationToken);
        return stored is null ? [] : WorkflowSerializer.Read(stored, await reading.OptionsAsync(db, agents, int.MaxValue, cancellationToken)).Agents;
    }

    /// <summary>The names of agents the workflow's widgets name that the list doesn't hold.</summary>
    /// <param name="workflow">The workflow.</param>
    /// <param name="catalog">The widget catalog.</param>
    /// <param name="agents">The agents known.</param>
    /// <returns>The names, each once.</returns>
    public static List<string> Missing(WorkflowDocument workflow, IWidgetCatalog catalog, IReadOnlyList<AgentDefinition>? agents) =>
        [.. WorkflowReferences.NamedAgents(workflow, catalog).Select(named => named.Name).Distinct(StringComparer.OrdinalIgnoreCase).Where(name => AgentDefinition.Find(agents, name) is null)];

    /// <summary>The first list with those of the second whose names it doesn't hold.</summary>
    /// <param name="agents">The agents that stay as they are.</param>
    /// <param name="more">The agents to add.</param>
    /// <returns>Both together.</returns>
    public static IReadOnlyList<AgentDefinition> Merge(IReadOnlyList<AgentDefinition>? agents, IReadOnlyList<AgentDefinition> more)
    {
        var all = new List<AgentDefinition>(agents ?? []);

        // The filter looks at the list as it grows, so a name that comes twice in the second list is added once.
        foreach (var agent in more.Where(agent => AgentDefinition.Find(all, agent.Name) is null))
        {
            all.Add(agent);
        }

        return all;
    }
}
