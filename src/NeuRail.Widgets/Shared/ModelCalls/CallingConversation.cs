using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Widgets;
using NeuRail.Widgets.Models;
using Microsoft.Extensions.AI;

namespace NeuRail.Widgets.Shared.ModelCalls;

/// <summary>
/// A conversation in which a model may call things (R7.3, DEC-139), the same on Claude, Ollama and OpenAI-compatible
/// servers. One turn is <see cref="AskAsync"/>, then one <see cref="Answer"/> with a result for every call of that turn.
/// It has no loop, budget or approval: those belong to the caller, <see cref="CallLoop"/>, which runs <see cref="ModelCall.RunAsync"/>.
/// <list type="bullet">
/// <item>The history only grows, and what the model sent goes back as it came. Claude signs its thinking and refuses a
/// history that was changed.</item>
/// <item>What is offered stays the same for the whole conversation, for the same reason.</item>
/// <item>A turn that was cut off or declined throws: none of its calls can run, and none of its text passes for an answer.</item>
/// </list>
/// </summary>
internal sealed class CallingConversation
{
    private readonly IChatClient _chat;
    private readonly ChatOptions _options;
    private readonly IReadOnlyList<IModelCallable> _offered;
    private readonly List<ChatMessage> _messages;
    private IReadOnlyList<ModelCall> _open = [];
    private bool _ended;

    /// <summary>Starts a conversation.</summary>
    /// <param name="setup">The model and its options.</param>
    /// <param name="messages">The question, and what goes before it; the setup's system prompt is added.</param>
    /// <param name="offered">What the model may call; at least one, each with a name of its own.</param>
    public CallingConversation(ModelSetup setup, IEnumerable<ChatMessage> messages, IReadOnlyList<IModelCallable> offered)
    {
        ArgumentOutOfRangeException.ThrowIfZero(offered.Count);
        if (offered.GroupBy(each => each.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(group => group.Count() > 1) is { } twice)
        {
            throw new WidgetException($"\"{twice.Key}\" is offered to the model twice.", "Keep one of them.");
        }

        _chat = setup.Chat;
        _offered = [.. offered];
        _messages = setup.Messages(messages);
        _options = setup.Options.Clone();
        _options.Tools = [.. _offered.Select(Declare)];
    }

    /// <summary>The conversation so far, as it is sent.</summary>
    public IReadOnlyList<ChatMessage> Messages => _messages;

    /// <summary>The answer that was cut off or declined, for what it took; <see langword="null"/> while there is none.</summary>
    public ChatResponse? Unusable { get; private set; }

    /// <summary>Asks the model.</summary>
    /// <param name="mayCall">
    /// Whether it may call something. <see langword="false"/> asks for a last answer from what it has: what was offered is
    /// still sent, because Claude needs it unchanged, and any call that comes back all the same is ignored.
    /// </param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The model's text, its calls and the tokens it took.</returns>
    /// <exception cref="WidgetException">The answer was cut off or declined.</exception>
    public async Task<ModelTurn> AskAsync(bool mayCall, CancellationToken cancellationToken)
    {
        if (_open.Count > 0 || _ended)
        {
            throw new InvalidOperationException(_ended ? "The conversation has had its last answer." : "Answer the calls of the last turn first.");
        }

        var options = _options.Clone();
        options.ToolMode = mayCall ? ChatToolMode.Auto : ChatToolMode.None;
        var response = await _chat.GetResponseAsync(_messages, options, cancellationToken);
        if (Problem(response) is { } problem)
        {
            (_ended, Unusable) = (true, response);
            throw problem;
        }

        _messages.AddRange(response.Messages);
        _open = mayCall
            ? [.. response.Messages.SelectMany(message => message.Contents).OfType<FunctionCallContent>().Where(call => !call.InformationalOnly).Select(call => ModelCall.Read(call, _offered))]
            : [];
        _ended = !mayCall;
        return new ModelTurn(response.Text, _open, response.Usage);
    }

    /// <summary>Gives the model the results of its last turn's calls.</summary>
    /// <param name="results">One result per call, in the order of <see cref="ModelTurn.Calls"/>; a refused call has one too.</param>
    public void Answer(IReadOnlyList<ModelCallResult> results)
    {
        if (_open.Count == 0 || results.Count != _open.Count)
        {
            throw new ArgumentException($"The last turn has {_open.Count} calls to answer, not {results.Count}.", nameof(results));
        }

        // One message for all of them, as Claude wants it. The exception marks a failure for providers that have such a
        // mark; the others read it in the text.
        _messages.Add(new ChatMessage(ChatRole.Tool, [.. _open.Zip(results, (call, result) => (AIContent)new FunctionResultContent(call.Id, result.Failed ? $"Error: {result.Text}" : result.Text)
        {
            Exception = result.Failed ? new WidgetException(result.Text) : null,
        })]));
        _open = [];
    }

    // An unknown reason counts as cut off: Claude has one for a call that doesn't fit its schema, and may get more.
    // No reason at all is fine for text, but then nobody can say that its calls are whole.
    private static WidgetException? Problem(ChatResponse response) =>
        response.FinishReason is not { } reason
            ? response.Messages.Any(message => message.Contents.Any(content => content is FunctionCallContent)) ? Stopped() : null
        : reason == ChatFinishReason.Stop || reason == ChatFinishReason.ToolCalls ? null
        : reason == ChatFinishReason.Length ? new WidgetException("The model's answer was cut off at its output limit, so it isn't used and nothing it asked for ran.", "Raise Max output tokens in the widget or its assistant.")
        : reason == ChatFinishReason.ContentFilter ? new WidgetException("The model declined to answer this, so nothing it asked for ran.", "Change the prompt or the input, or pick another model.")
        : Stopped();

    private static WidgetException Stopped() =>
        new("The model stopped before its answer was complete, so it isn't used and nothing it asked for ran.", "Run it again. If it keeps happening, pick another model.");

    private static AIFunctionDeclaration Declare(IModelCallable callable)
    {
        var properties = new JsonObject();
        foreach (var input in callable.Inputs)
        {
            var property = new JsonObject { ["type"] = "string" };
            if (!string.IsNullOrWhiteSpace(input.Description))
            {
                property["description"] = input.Description;
            }

            properties[input.Name] = property;
        }

        var schema = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = properties,
            ["required"] = new JsonArray([.. callable.Inputs.Where(input => !callable.Optional.Contains(input.Name)).Select(input => (JsonNode)input.Name)]),
            ["additionalProperties"] = false,
        };
        return AIFunctionFactory.CreateDeclaration(callable.Name, callable.Description, JsonSerializer.SerializeToElement(schema));
    }
}

/// <summary>What a model did with its turn.</summary>
/// <param name="Text">What it wrote; its answer when it called nothing.</param>
/// <param name="Calls">What it wants to call, checked; every one needs an answer.</param>
/// <param name="Usage">The tokens of this turn, or <see langword="null"/> when the server doesn't say.</param>
internal sealed record ModelTurn(string Text, IReadOnlyList<ModelCall> Calls, UsageDetails? Usage);
