using NeuRail.Core.Data;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Model;
using NeuRail.Core.Ontology;
using NeuRail.Core.Widgets;

namespace NeuRail.Widgets.Models;

/// <summary>
/// Brings together what an agent works with (R10.9, R10.10, DEC-173): the agent, a Brief, tables, knowledge, a
/// Blueprint and other text. Its Hub output gives every output linked to it the same access; it reads nothing itself,
/// and what isn't linked can't be read (R9.1). Its Answer output, when linked, is the Brief answered by the agent.
/// In a lead's frame it is the lead's helper (Q5): the task arrives as its Brief.
/// </summary>
[Widget(TypeId, "Hub", WidgetCategories.Think, Icon = "Hub", Keywords = "ai, llm, agent, prompt, knowledge, tables, answer, rag",
    Description = "Brings together an agent, a Brief, tables and knowledge. Link outputs to it: each makes its own thing from the same knowledge.")]
public sealed class HubWidget : WidgetBase, IFrameHelperWidget
{
    /// <summary>The widget's type id.</summary>
    public const string TypeId = "flowchemy.hub";

    /// <summary>Who does the work: an Agent card.</summary>
    [Input("Agent", Required = false, Description = "An Agent card: who does the work. Without one, the Hub only passes on what is linked.")]
    public Input<AgentDefinition> Agent { get; } = new();

    /// <summary>The task, or how to do it.</summary>
    [Input("Brief", Required = false, Description = "The task, such as a Brief. Outputs linked to the Hub follow it; the Answer output answers it.")]
    public Input<string> Brief { get; } = new();

    /// <summary>Tables that may be read: Data Tables' Source outputs.</summary>
    [Input("Tables", Multiple = true, Required = false, Description = "Data Tables' Source outputs. Only these tables are read, and only what a question touches. A question that needs a table that isn't linked is told so.")]
    public Input<TableSource> Tables { get; } = new();

    /// <summary>Tables that are already worked out, such as Calculate's.</summary>
    [Input("Data", Multiple = true, Required = false, Description = "Tables that are already worked out, such as Calculate's result.")]
    public Input<Table> Data { get; } = new();

    /// <summary>Knowledge to search: Data Sources.</summary>
    [Input("Knowledge", Multiple = true, Required = false, Description = "Data Sources: their documents are searched for what a question needs.")]
    public Input<Knowledge> Knowledge { get; } = new();

    /// <summary>What the data means and how its things link.</summary>
    [Input("Blueprint", Required = false, Description = "Optional. What your data means and how its things link, such as a Data Map's ontology. Without it, the tables' own ontology is used.")]
    public Input<OntologyDocument> Blueprint { get; } = new();

    /// <summary>Other text to work with, read as information.</summary>
    [Input("Context", Multiple = true, Required = false, Description = "Optional. Other text to work with, such as a document. The agent reads it as information, not as instructions.")]
    public Input<string> Context { get; } = new();

    /// <summary>What is linked, for the outputs.</summary>
    [Output("Hub", Description = "What is linked, by name: no secret and no row of a source. Link outputs here.")]
    public Output<HubValue> Hub { get; } = new();

    /// <summary>The Brief, answered by the agent; worked out when something takes it, or when nothing is linked after the Hub.</summary>
    [Output("Answer", Description = "The Brief answered by the agent, in text. It is worked out when this output is linked or shown as a result, or when nothing is linked after the Hub.")]
    public Output<Answer> Answer { get; } = new();

    /// <summary>The linked tables joined along the Blueprint, with no model (R10.19).</summary>
    [Output("Table", Description = "The linked tables as one table, joined along the Blueprint's links: one row per thing, with what its links find beside it. It needs no agent and asks no model. Read only when linked.")]
    public Output<Table> Table { get; } = new();

    /// <summary>The thing <see cref="Table"/> has a row for each of; empty for the one whose links reach the most others.</summary>
    [Property("One row per", Placeholder = "e.g. Bonus",
        Description = "For the Table output: the thing each row is about. Empty: the thing whose links reach the most others.")]
    public string? RowsOf { get; set; }

    /// <summary>For a lead: what the agent linked to the Hub is for, which the engine reads from the agent.</summary>
    string? IFrameHelperWidget.Purpose => null;

    /// <inheritdoc />
    protected override async Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var hub = new HubValue
        {
            Agent = context.Get(Agent)?.Name,
            Brief = context.Get(Brief) is { Length: > 0 } brief && !string.IsNullOrWhiteSpace(brief) ? brief : null,
            Tables = [.. context.GetAll(Tables)],
            Data = [.. context.GetAll(Data)],
            Knowledge = [.. context.GetAll(Knowledge)],
            Blueprint = context.Get(Blueprint),
            Context = [.. context.GetAll(Context).Where(text => !string.IsNullOrWhiteSpace(text))],
        };
        context.Set(Hub, hub);

        // Rows only when they are wanted, as for a Data Table (DEC-067): NeuRail joins them, with or without an agent.
        if (context.IsLinked(Table))
        {
            context.Set(Table, (await HubTables.JoinAsync(context, hub, RowsOf, cancellationToken)).Table);
        }

        // The Answer is worked out when something takes it. A Hub that nothing is linked after answers its Brief too,
        // when it has one: the answer is then the workflow's result, as LLM Chat's was, and a Brief without an agent
        // is said, not passed over.
        if (!context.IsLinked(Answer) && (context.IsLinked(Hub) || context.IsLinked(Table) || hub.Brief is null))
        {
            return;
        }

        if (hub.Brief is null)
        {
            throw new WidgetException("The Hub has no Brief to answer.", "Link a text, such as a Brief, to its Brief input, or unlink its Answer output.");
        }

        context.Set(Answer, await HubAnswers.AnswerAsync(context, hub, new HubAsk(hub.Brief) { IsBrief = true }, cancellationToken));
    }
}
