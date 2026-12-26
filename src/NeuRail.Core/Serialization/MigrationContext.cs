using NeuRail.Core.Model;

namespace NeuRail.Core.Serialization;

/// <summary>
/// What a read knows of the project while it upgrades a workflow's widgets (DEC-172): the agents the project has, and
/// what the workspace's assistants held as saved setups before agents took that over. A migration that turns a widget's
/// own model settings into an agent asks <see cref="Adopt"/> for the agent to name; the read then hands the agents it
/// made to whoever stores the workflow, so they join the project when the upgrade is saved.
/// </summary>
public sealed class MigrationContext
{
    private readonly List<AgentDefinition> _agents;
    private readonly List<AgentDefinition> _made = [];
    private readonly Dictionary<string, AgentDefinition> _setups;

    /// <summary>Creates the context of one read.</summary>
    /// <param name="agents">The project's agents; none when <see langword="null"/>.</param>
    /// <param name="savedSetups">
    /// The saved setups of the workspace's assistants, each as an agent with the assistant's name; none when
    /// <see langword="null"/>. A file that is read where no assistant is known has none.
    /// </param>
    public MigrationContext(IReadOnlyList<AgentDefinition>? agents = null, IReadOnlyList<AgentDefinition>? savedSetups = null)
    {
        _agents = [.. (agents ?? []).Where(agent => agent is not null)];
        _setups = new Dictionary<string, AgentDefinition>(StringComparer.OrdinalIgnoreCase);
        foreach (var setup in savedSetups ?? [])
        {
            if (setup?.Name is { Length: > 0 } name)
            {
                _setups[name] = setup;
            }
        }
    }

    /// <summary>The project's agents with the ones this read made.</summary>
    public IReadOnlyList<AgentDefinition> Agents => _agents;

    /// <summary>The agents this read made, in the order they were made.</summary>
    public IReadOnlyList<AgentDefinition> Made => _made;

    /// <summary>What an assistant held as its saved setup: its role, dials, prompt, temperature and reply length.</summary>
    /// <param name="assistant">The assistant's name.</param>
    /// <returns>The setup as an agent of that name, or <see langword="null"/> when the read knows none.</returns>
    public AgentDefinition? SavedSetup(string? assistant) =>
        !string.IsNullOrWhiteSpace(assistant) && _setups.TryGetValue(assistant, out var setup) ? setup : null;

    /// <summary>
    /// Gives the project an agent that does the wanted work: one it has already, whatever its name, or a new one named
    /// as wanted, with a number when the name is taken by an agent that works differently. Nobody checked the settings
    /// an upgrade reads, so the agent is first brought within the rules (<see cref="AgentDefinition.Fitted"/>).
    /// </summary>
    /// <param name="wanted">The agent a widget's settings describe, with the name to give it.</param>
    /// <returns>
    /// The agent to name in the widget, or <see langword="null"/> when the project holds as many agents as it may
    /// (<see cref="AgentDefinition.MaxPerProject"/>) and none does this work.
    /// </returns>
    public AgentDefinition? Adopt(AgentDefinition wanted)
    {
        ArgumentNullException.ThrowIfNull(wanted);
        var fitted = wanted.Fitted();
        if (_agents.FirstOrDefault(agent => agent.SameWorkAs(fitted)) is { } same)
        {
            return same;
        }

        if (_agents.Count >= AgentDefinition.MaxPerProject)
        {
            return null;
        }

        var made = fitted with { Name = AgentDefinition.FreeName(_agents, fitted.Name) };
        _agents.Add(made);
        _made.Add(made);
        return made;
    }
}
