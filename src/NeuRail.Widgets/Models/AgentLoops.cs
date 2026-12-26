using NeuRail.Core.Model;
using NeuRail.Core.Widgets;
using NeuRail.Widgets.Shared.ModelCalls;
using Microsoft.Extensions.AI;

namespace NeuRail.Widgets.Models;

/// <summary>
/// Runs an agent's loop (DEC-140, DEC-141, DEC-172): its model with the tools it lists, within its steps and tokens and
/// the run's budget, asking before a call as the agent says. One place for every widget that lets an agent work.
/// </summary>
internal static class AgentLoops
{
    /// <summary>Lets the agent answer the messages, calling its tools as it needs them.</summary>
    /// <param name="context">The run context.</param>
    /// <param name="agent">The agent.</param>
    /// <param name="instructions">The widget's own instructions, put before the agent's.</param>
    /// <param name="messages">The conversation after the system prompt.</param>
    /// <param name="cancellationToken">Cancels the calls.</param>
    /// <param name="more">What the model may call besides the agent's tools, such as what a Hub offers.</param>
    /// <returns>The answer and what the loop used.</returns>
    public static async Task<CallLoopResult> AnswerAsync(
        IWidgetContext context, AgentDefinition agent, string instructions, IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken, IReadOnlyList<IModelCallable>? more = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(agent);
        var tools = new List<IModelCallable>(more ?? []);
        foreach (var tool in agent.Tools ?? [])
        {
            tools.Add(await CallableTool.FindAsync(new ToolRef(tool), context, cancellationToken));
        }

        var model = (await AgentModels.ResolveAsync(context, agent, cancellationToken)).WithInstructions(instructions);
        var loop = new CallLoop(model, tools, new CallBudget(agent.Steps, agent.Tokens, context.Budget), agent.AskBeforeEveryCall, context);
        return await loop.RunAsync([.. messages], cancellationToken);
    }
}
