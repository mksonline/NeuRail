using NeuRail.Core.Data;
using NeuRail.Core.Widgets;

namespace NeuRail.Widgets.Models;

/// <summary>
/// The base of outputs that make something from a Hub (R10.11, DEC-173): it holds the <see cref="Hub"/> input and lets
/// the Hub's agent work (<see cref="AskAsync(IWidgetContext, HubValue, string, CancellationToken)"/>), with the agent's loop, its tools, its approvals and its budgets
/// (DEC-140, DEC-141), from the knowledge and the tables the Hub links and nothing else.
/// </summary>
/// <remarks>
/// Overriders: say what to make in the question of <see cref="AskAsync(IWidgetContext, HubValue, string, CancellationToken)"/>, and shape the answer into the output. An
/// output that can also work from ready data, with no model, checks <see cref="LinkedHub"/> first.
/// </remarks>
public abstract class OutputWidgetBase : WidgetBase
{
    /// <summary>The Hub: the agent and what it may read.</summary>
    [Input("Hub", Required = false, Description = "A Hub: its agent does the work, from what is linked to the Hub and nothing else.")]
    public Input<HubValue> Hub { get; } = new();

    /// <summary>The linked Hub's value, or <see langword="null"/> when no Hub is linked.</summary>
    /// <param name="context">The run context.</param>
    /// <returns>What is linked to the Hub.</returns>
    protected HubValue? LinkedHub(IWidgetContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Get(Hub);
    }

    /// <summary>The linked Hub's value.</summary>
    /// <param name="context">The run context.</param>
    /// <returns>What is linked to the Hub.</returns>
    /// <exception cref="WidgetException">No Hub is linked.</exception>
    protected HubValue RequireHub(IWidgetContext context) => LinkedHub(context)
        ?? throw new WidgetException("No Hub is linked.", "Link a Hub's Hub output to the Hub input.");

    /// <summary>Lets the Hub's agent answer a question or do a task, from what the Hub links.</summary>
    /// <param name="context">The run context.</param>
    /// <param name="hub">What is linked to the Hub.</param>
    /// <param name="question">The question, or what to make.</param>
    /// <param name="cancellationToken">Cancels the reads and the calls.</param>
    /// <returns>The answer, with the passages it cites.</returns>
    /// <exception cref="WidgetException">The Hub has no agent, or something it links can't be read.</exception>
    protected static Task<Answer> AskAsync(IWidgetContext context, HubValue hub, string question, CancellationToken cancellationToken) =>
        HubAnswers.AnswerAsync(context, hub, new HubAsk(question), cancellationToken);

    /// <summary>Lets the Hub's agent answer, with the conversation so far and the way the answer is wanted.</summary>
    /// <param name="context">The run context.</param>
    /// <param name="hub">What is linked to the Hub.</param>
    /// <param name="ask">The question and how the answer is wanted.</param>
    /// <param name="cancellationToken">Cancels the reads and the calls.</param>
    /// <returns>The answer, with the passages it cites.</returns>
    private protected static Task<Answer> AskAsync(IWidgetContext context, HubValue hub, HubAsk ask, CancellationToken cancellationToken) =>
        HubAnswers.AnswerAsync(context, hub, ask, cancellationToken);
}
