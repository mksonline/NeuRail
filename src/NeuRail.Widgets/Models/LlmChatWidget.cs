using NeuRail.Core.Descriptors;
using NeuRail.Core.Ontology;
using NeuRail.Core.Widgets;
using NeuRail.Widgets.Shared;
using Microsoft.Extensions.AI;

namespace NeuRail.Widgets.Models;

/// <summary>
/// Sends a prompt to a chat model and returns the reply, through an assistant or a connection and a model
/// (<see cref="ModelWidgetBase"/>).
/// </summary>
[Widget("flowchemy.llm-chat", "LLM Chat", WidgetCategories.Think, Version = 2, Icon = "SmartToy", Keywords = "ai, llm, model, prompt, assistant, completion",
    Description = "Sends a prompt to a chat model, directly or through an assistant, and returns the reply.")]
public sealed class LlmChatWidget : ModelWidgetBase
{
    /// <summary>The prompt.</summary>
    [Input("Prompt")]
    public Input<string> Prompt { get; } = new();

    /// <summary>
    /// An ontology, such as a Data Map's: the model is told the confirmed things the prompt touches and how they link
    /// (the context pack, spec §5.6), within <see cref="OntologyContextPackBuilder.DefaultBudgetTokens"/> tokens.
    /// </summary>
    [Input("Ontology", Required = false, Description = "Optional. Tells the model what your data means: the confirmed things the prompt touches, and how they link.")]
    public Input<OntologyDocument> Ontology { get; } = new();

    /// <summary>The model's reply.</summary>
    [Output("Response")]
    public Output<string> Response { get; } = new();

    /// <inheritdoc />
    protected override async Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        var model = await ResolveAsync(context, cancellationToken);
        var prompt = context.Get(Prompt) ?? string.Empty;
        List<ChatMessage> messages = [new(ChatRole.User, prompt)];
        if (context.Get(Ontology) is { } ontology)
        {
            var pack = ContextPacks.Build(context, ontology, prompt);
            messages.Insert(0, new ChatMessage(ChatRole.System, pack.Text));
        }

        var reply = await model.Chat.GetResponseAsync(model.Messages(messages), model.Options, cancellationToken);
        context.Set(Response, reply.Text);
    }
}
