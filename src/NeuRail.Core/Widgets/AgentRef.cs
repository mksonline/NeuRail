namespace NeuRail.Core.Widgets;

/// <summary>
/// A reference to an agent of the project by name (R10.6, DEC-172). The project's Configuration holds the agent
/// (<see cref="Model.AgentDefinition"/>); a run finds it through <see cref="Services.IProjectAgents"/>, so a widget in a
/// workflow file carries only the name.
/// </summary>
/// <param name="Name">The agent's name, for example <c>Analyst</c>.</param>
public readonly record struct AgentRef(string Name)
{
    /// <summary>Whether no agent is chosen.</summary>
    public bool IsEmpty => string.IsNullOrWhiteSpace(Name);

    /// <inheritdoc />
    public override string ToString() => Name ?? string.Empty;
}
