using NeuRail.Core.Widgets;
using Microsoft.Extensions.AI;

namespace NeuRail.Widgets.Models;

/// <summary>
/// Sends a prompt to a chat model and returns the reply, through an assistant or a connection and a model
/// (<see cref="ModelWidgetBase"/>).
/// </summary>
[Widget("flowchemy.llm-chat", "LLM Chat", "Models", Icon = "SmartToy",
    Description = "Sends a prompt to a chat model, directly or through an assistant, and returns the reply.")]
public sealed class LlmChatWidget : ModelWidgetBase
{
    /// <summary>The prompt.</summary>
    [Input("Prompt")]
    public Input<string> Prompt { get; } = new();

    /// <summary>The model's reply.</summary>
    [Output("Response")]
    public Output<string> Response { get; } = new();

    /// <inheritdoc />
    protected override async Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        var model = await ResolveAsync(context, cancellationToken);
        var reply = await model.Chat.GetResponseAsync(model.Messages(new ChatMessage(ChatRole.User, context.Get(Prompt))), model.Options, cancellationToken);
        context.Set(Response, reply.Text);
    }
}
