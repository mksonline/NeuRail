using NeuRail.Core.Data;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Models;

/// <summary>
/// The Chat tab's widget (R10.12, DEC-173): the Hub's agent answers each message from what the Hub links, citing the
/// passages it used; a follow-up is first rewritten into a full question using the conversation. An answer stays in
/// the Chat tab: what is linked after the Conversation runs only when the person presses Use this, with the answer
/// they chose. A linked Question is answered when the workflow runs, and its answer goes on at once.
/// </summary>
[Widget(TypeId, "Conversation", WidgetCategories.Shape, Version = 3, Icon = "Forum", Keywords = "ai, llm, chat, rag, question, answer, citations, ask",
    Description = "A window to keep asking: the Hub's agent answers in the Chat tab. What is linked after it runs when you press Use this.")]
public sealed class ConversationWidget : OutputWidgetBase
{
    /// <summary>The widget's type id, kept from Chat.</summary>
    public const string TypeId = "flowchemy.chat";

    /// <summary>The most earlier turns sent to the model.</summary>
    public const int MaxHistoryTurns = HubAnswers.MaxHistoryTurns;

    /// <summary>What the answer says when no source is found and <see cref="RefuseWithoutSource"/> is on.</summary>
    public const string NoSourceAnswer = HubAnswers.NoSourceAnswer;

    /// <summary>The most rows read from each table (spec §5.6); the model sees them all as text.</summary>
    public const int MaxDataRows = HubAnswers.MaxDataRows;

    /// <summary>The checkpoint before each table read (DEC-070): a breakpoint there pauses before the query.</summary>
    public const string BeforeQuery = HubAnswers.BeforeQuery;

    /// <summary>A question to answer when the workflow runs; without a link, the Chat tab's message.</summary>
    [Input("Question", Required = false, Description = "Optional. A question to answer when the workflow runs: its answer goes on at once. Leave it unlinked to ask in the run panel's Chat tab.")]
    public Input<string> Question { get; } = new();

    /// <summary>The answer the person chose, or the answer to a linked question.</summary>
    [Output("Answer", Branch = true, Description = "The answer you chose with Use this in the Chat tab, or the answer to a linked Question. Until then, what is linked here doesn't run.")]
    public Output<Answer> Answer { get; } = new();

    /// <summary>How many passages to give the model.</summary>
    [Property("Passages", Min = 1, Max = 20, Group = PropertyGroup.Advanced, Description = "How many of the closest passages the model reads (top K).")]
    public int TopK { get; set; } = HubAnswers.DefaultPassages;

    /// <summary>Whether the answer carries its sources.</summary>
    [Property("Show sources", Editor = Editors.Toggle)]
    public bool ShowSources { get; set; } = true;

    /// <summary>Whether to say so, instead of guessing, when the sources don't cover the question.</summary>
    [Property("Refuse without a source", Editor = Editors.Toggle, Description = "Say so when the sources don't answer, instead of guessing.")]
    public bool RefuseWithoutSource { get; set; } = true;

    /// <inheritdoc />
    /// <remarks>
    /// What it gives comes from the Chat tab, a message or the answer chosen with Use this, which no step key holds: it
    /// runs every time, so one run's chosen answer is never given to another.
    /// </remarks>
    public override bool ActsOutsideRun => true;

    /// <inheritdoc />
    protected override async Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var session = context.Services.GetService<IChatSession>();
        var linked = context.Get(Question) is { Length: > 0 } text && !string.IsNullOrWhiteSpace(text) ? text : null;
        if (linked is null && session?.UseThis is { } chosen)
        {
            // Use this: the answer the person chose goes on as it is; nothing is asked again. A Conversation with a
            // linked Question isn't the Chat tab's, and answers its question as in any run.
            Trace(context, TraceKind.Decision, "Passed on the answer chosen in the Chat tab.");
            context.Set(Answer, chosen);
            return;
        }

        var question = linked ?? (session?.Message is { Length: > 0 } message ? message : null);
        if (question is null)
        {
            // A run that asks nothing leaves the Conversation waiting: what is linked after it doesn't run.
            Trace(context, TraceKind.Decision, "Nothing was asked: ask in the run panel's Chat tab, then press Use this to pass an answer on.");
            return;
        }

        var ask = new HubAsk(question)
        {
            History = session?.History ?? [],
            TopK = TopK,
            ShowSources = ShowSources,
            RefuseWithoutSource = RefuseWithoutSource,
        };
        var answer = await AskAsync(context, RequireHub(context), ask, cancellationToken);
        if (linked is not null)
        {
            context.Set(Answer, answer);
            return;
        }

        // The Chat tab shows the published answer with its citations; it goes on only with Use this.
        context.Publish(answer, "Answer");
    }
}
