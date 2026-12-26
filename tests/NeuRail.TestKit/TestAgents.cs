using NeuRail.Core.Model;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;

namespace NeuRail.TestKit;

/// <summary>
/// The agents of a test's project (DEC-172): a widget that names an agent finds it here. Add an agent before the run;
/// one added again under the same name replaces the first.
/// </summary>
public sealed class TestAgents : IProjectAgents
{
    private readonly List<AgentDefinition> _all = [];

    /// <inheritdoc />
    public IReadOnlyList<AgentDefinition> All => _all;

    /// <inheritdoc />
    public AgentDefinition? Find(AgentRef agent) => AgentDefinition.Find(_all, agent.Name);

    /// <summary>An agent that only names its model: no role, instructions or tools.</summary>
    /// <param name="assistant">The assistant it talks through; a test's chat client provider is asked for the credential of this name.</param>
    /// <param name="model">The model, or <see langword="null"/> for the assistant's first.</param>
    /// <param name="name">The agent's name, which the widget holds.</param>
    /// <returns>The agent.</returns>
    public static AgentDefinition On(string assistant, string? model, string name = "Agent") => new() { Name = name, Assistant = assistant, Model = model };

    /// <summary>Adds an agent, or replaces the one of the same name.</summary>
    /// <param name="agent">The agent.</param>
    /// <returns>These agents.</returns>
    public TestAgents Add(AgentDefinition agent)
    {
        ArgumentNullException.ThrowIfNull(agent);
        _all.RemoveAll(each => string.Equals(each.Name, agent.Name, StringComparison.OrdinalIgnoreCase));
        _all.Add(agent);
        return this;
    }
}

/// <summary>
/// Answers every assistant by its name: its connection is the credential of the same name, so a test's chat client
/// provider sees the assistant's name, and its default model is <see cref="DefaultModel"/>. It holds no saved setup.
/// </summary>
public sealed class AssistantsByName : IAssistantProvider
{
    /// <summary>The model an assistant answers with when the agent names none.</summary>
    public const string DefaultModel = "assistant-default";

    /// <inheritdoc />
    public Task<AssistantSettings> GetAsync(AssistantRef assistant, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new AssistantSettings { Credential = new CredentialRef(assistant.Name), Model = DefaultModel });
    }
}
