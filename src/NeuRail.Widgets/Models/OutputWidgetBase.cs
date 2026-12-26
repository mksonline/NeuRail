using NeuRail.Core.Data;
using NeuRail.Core.Widgets;
using NeuRail.Widgets.Shared;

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

    /// <summary>
    /// Makes what the output is asked for, from the Hub (R10.15, DEC-174): the request written on the output, or the
    /// Hub's Brief when the output has none. Without a Hub it makes nothing: the output then shapes ready data, with no model.
    /// </summary>
    /// <param name="context">The run context.</param>
    /// <param name="request">What to make, as written on the output; empty for the Hub's Brief.</param>
    /// <param name="form">How the answer must be written, when the output reads it as data; <see langword="null"/> for free text.</param>
    /// <param name="cancellationToken">Cancels the reads and the calls.</param>
    /// <param name="notesInText">
    /// Whether what wasn't read is written under the answer, for an output a person reads as text. Otherwise it is said
    /// in the run's trace: an output that reads the answer as data, draws it or speaks it would take the notes for content.
    /// </param>
    /// <returns>The agent's answer, or <see langword="null"/> when no Hub is linked.</returns>
    /// <exception cref="WidgetException">A Hub is linked, and neither the output nor the Hub says what to make.</exception>
    protected async Task<Answer?> MakeAsync(IWidgetContext context, string? request, string? form, CancellationToken cancellationToken, bool notesInText = false)
    {
        if (LinkedHub(context) is not { } hub)
        {
            return null;
        }

        var written = !string.IsNullOrWhiteSpace(request);
        var task = written ? request!.Trim() : hub.Brief
            ?? throw new WidgetException("There is nothing to make from the Hub.", "Write what to make in Request, or link a Brief to the Hub.");
        return await HubAnswers.AnswerAsync(context, hub, new HubAsk(form is null ? task : $"{task}\n\n{form}") { IsBrief = !written, NotesApart = !notesInText }, cancellationToken);
    }

    /// <summary>Makes a table from the Hub: the agent answers with rows, which are read and checked (R10.14).</summary>
    /// <param name="context">The run context.</param>
    /// <param name="request">Which rows to make; empty for the Hub's Brief.</param>
    /// <param name="columns">The columns wanted, in order; empty for the columns the answer has.</param>
    /// <param name="name">The table's name.</param>
    /// <param name="cancellationToken">Cancels the reads and the calls.</param>
    /// <returns>The table, or <see langword="null"/> when no Hub is linked.</returns>
    /// <exception cref="WidgetException">The answer holds no table.</exception>
    protected async Task<Table?> MakeTableAsync(IWidgetContext context, string? request, IReadOnlyList<string> columns, string name, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(columns);
        if (await MakeAsync(context, request, TableText.Form(columns), cancellationToken) is not { } answer)
        {
            return null;
        }

        return TableText.Parse(answer.Text, columns, name)
            ?? throw new WidgetException("The agent's answer holds no table.", "Say in Request which rows and columns you want, or give the agent a model that keeps to a format.");
    }

    /// <summary>Lets the Hub's agent answer, with the conversation so far and the way the answer is wanted.</summary>
    /// <param name="context">The run context.</param>
    /// <param name="hub">What is linked to the Hub.</param>
    /// <param name="ask">The question and how the answer is wanted.</param>
    /// <param name="cancellationToken">Cancels the reads and the calls.</param>
    /// <returns>The answer, with the passages it cites.</returns>
    private protected static Task<Answer> AskAsync(IWidgetContext context, HubValue hub, HubAsk ask, CancellationToken cancellationToken) =>
        HubAnswers.AnswerAsync(context, hub, ask, cancellationToken);
}
