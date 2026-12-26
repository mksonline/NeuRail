using NeuRail.Core.Model;
using NeuRail.Core.Widgets;
using Microsoft.Extensions.AI;

namespace NeuRail.Widgets.Models;

/// <summary>
/// The base of widgets that call a chat model through an agent of the project (R10.8, DEC-172): the agent says which
/// assistant and model, who does the work and how. It holds the <see cref="Agent"/> property and resolves it into a chat
/// client, its options and the system prompt (<see cref="ResolveAsync"/>).
/// </summary>
public abstract class ModelWidgetBase : WidgetBase
{
    /// <summary>The agent of the project that does the work.</summary>
    [Property("Agent", Required = true, Description = "Who does the work: an agent of the project, with its assistant, its role and its instructions.")]
    public AgentRef Agent { get; set; }

    /// <summary>The agent the widget names, from the project's.</summary>
    /// <param name="context">The run context.</param>
    /// <returns>The agent.</returns>
    /// <exception cref="WidgetException">The project has no agent of that name.</exception>
    protected AgentDefinition FindAgent(IWidgetContext context) => AgentModels.Find(context, Agent);

    /// <summary>Resolves the agent into what a call to the model needs.</summary>
    /// <param name="context">The run context.</param>
    /// <param name="cancellationToken">Cancels the lookups.</param>
    /// <returns>The chat client (owned by the provider: don't dispose it), the options and the system prompt.</returns>
    protected Task<ModelSetup> ResolveAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return AgentModels.ResolveAsync(context, FindAgent(context), cancellationToken);
    }
}

/// <summary>What a call to the model needs, from <see cref="ModelWidgetBase.ResolveAsync"/>.</summary>
/// <param name="Chat">The chat client; the provider owns it.</param>
/// <param name="Options">The model, temperature and output limit.</param>
/// <param name="SystemPrompt">The role's prompt and the agent's instructions together, if any.</param>
public sealed record ModelSetup(IChatClient Chat, ChatOptions Options, string? SystemPrompt)
{
    /// <summary>The messages for a call: the system prompt, if any, then the given ones.</summary>
    /// <param name="messages">The conversation after the system prompt.</param>
    /// <returns>The messages to send.</returns>
    public List<ChatMessage> Messages(params IEnumerable<ChatMessage> messages) =>
        [.. SystemPrompt is null ? [] : new[] { new ChatMessage(ChatRole.System, SystemPrompt) }, .. messages];
}
