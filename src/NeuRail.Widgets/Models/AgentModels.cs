using NeuRail.Core.Model;
using NeuRail.Core.Roles;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Models;

/// <summary>
/// Turns an agent of the project into what a call to its model needs (DEC-172): the one place that reads an agent's
/// assistant, model, role, instructions, creativity and reply length, for every widget that names an agent or is
/// handed one.
/// </summary>
internal static class AgentModels
{
    /// <summary>Finds the agent a widget names among the project's.</summary>
    /// <param name="context">The run context.</param>
    /// <param name="agent">The name the widget holds.</param>
    /// <returns>The agent.</returns>
    /// <exception cref="WidgetException">The widget names no agent, or the project has none of that name.</exception>
    public static AgentDefinition Find(IWidgetContext context, AgentRef agent)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (agent.IsEmpty)
        {
            throw new WidgetException("No agent is chosen.", "Pick an agent of the project in the widget, or make one.");
        }

        return context.Services.GetService<IProjectAgents>()?.Find(agent)
            ?? throw new WidgetException($"The project has no agent named \"{agent.Name}\".", "Pick another agent in the widget, or make this one again.");
    }

    /// <summary>Says which assistant and model the agent talks to, without opening a connection.</summary>
    /// <param name="context">The run context.</param>
    /// <param name="agent">The agent.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>The assistant, the connection to open and the model: the agent's own, else the assistant's first.</returns>
    /// <exception cref="WidgetException">The agent names no assistant, or the workspace has none of that name.</exception>
    public static async Task<AgentModel> ModelAsync(IWidgetContext context, AgentDefinition agent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(agent);
        if (string.IsNullOrWhiteSpace(agent.Assistant))
        {
            throw new WidgetException($"The agent \"{agent.Name}\" has no assistant.", "Open the agent and pick the assistant it talks through.");
        }

        var assistant = agent.Assistant.Trim();
        var settings = await context.Services.GetRequiredService<IAssistantProvider>().GetAsync(new AssistantRef(assistant), cancellationToken);
        return new AgentModel(assistant, settings.Credential, string.IsNullOrWhiteSpace(agent.Model) ? settings.Model : agent.Model.Trim());
    }

    /// <summary>The same for the agent a widget names.</summary>
    /// <param name="context">The run context.</param>
    /// <param name="agent">The name the widget holds.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>The assistant, the connection to open and the model.</returns>
    public static Task<AgentModel> ModelAsync(IWidgetContext context, AgentRef agent, CancellationToken cancellationToken) =>
        ModelAsync(context, Find(context, agent), cancellationToken);

    /// <summary>Resolves the agent into a chat client, its options and the system prompt.</summary>
    /// <param name="context">The run context.</param>
    /// <param name="agent">The agent.</param>
    /// <param name="cancellationToken">Cancels the lookups.</param>
    /// <returns>What a call to the model needs.</returns>
    public static async Task<ModelSetup> ResolveAsync(IWidgetContext context, AgentDefinition agent, CancellationToken cancellationToken)
    {
        var model = await ModelAsync(context, agent, cancellationToken);
        var chat = await context.Services.GetRequiredService<IChatClientProvider>().GetAsync(model.Credential, cancellationToken);
        var systemPrompt = RoleCatalog.SystemPrompt(RoleCatalog.Find(agent.Role), agent.RoleDials, agent.Instructions);
        var options = new ChatOptions { ModelId = model.Model, Temperature = (float?)agent.Temperature, MaxOutputTokens = agent.MaxOutputTokens };
        return new ModelSetup(chat, options, systemPrompt);
    }
}

/// <summary>Which model an agent talks to, from <see cref="AgentModels.ModelAsync(IWidgetContext, AgentDefinition, CancellationToken)"/>.</summary>
/// <param name="Assistant">The assistant's name.</param>
/// <param name="Credential">The connection a chat client is opened with.</param>
/// <param name="Model">The model's name.</param>
internal sealed record AgentModel(string Assistant, CredentialRef Credential, string Model);
