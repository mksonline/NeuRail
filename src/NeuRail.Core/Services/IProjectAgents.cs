using NeuRail.Core.Model;
using NeuRail.Core.Widgets;

namespace NeuRail.Core.Services;

/// <summary>
/// The agents of the run's project (R10.6, DEC-172), as the run was given them. A widget that names an agent asks here
/// for what the agent is; it gets no secret, since an agent holds none.
/// </summary>
public interface IProjectAgents
{
    /// <summary>The project's agents, in the order of its Configuration.</summary>
    IReadOnlyList<AgentDefinition> All { get; }

    /// <summary>Finds an agent by name, ignoring case.</summary>
    /// <param name="agent">The agent a widget names.</param>
    /// <returns>The agent, or <see langword="null"/> when the project has none of that name.</returns>
    AgentDefinition? Find(AgentRef agent);
}
