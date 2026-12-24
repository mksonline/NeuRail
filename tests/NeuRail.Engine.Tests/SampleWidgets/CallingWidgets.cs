using System.Text.Json.Serialization;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace NeuRail.Engine.Tests.SampleWidgets;

/// <summary>Calls the helpers in its frame as <see cref="Script"/> says, one line per call: <c>id|task</c>, with @ for $ (DEC-145).</summary>
[Widget("test.lead", "Lead", "Testing")]
public sealed class LeadSampleWidget : WidgetBase, ICallingFrameWidget
{
    /// <summary>What it works on.</summary>
    [Input("Task", Required = false)]
    public Input<string> Task { get; } = new();

    /// <summary>The helpers' answers.</summary>
    [Input("From helpers", Required = false, Multiple = true)]
    public Input<string> FromHelpers { get; } = new();

    /// <summary>The task for a helper.</summary>
    [Output("To helpers")]
    public Output<string> ToHelpers { get; } = new();

    /// <summary>One line per call: the answer, or the problem.</summary>
    [Output("Answer")]
    public Output<string> Answer { get; } = new();

    /// <summary>The step's label before each call and at the end.</summary>
    [Output("Labels")]
    public Output<string> Labels { get; } = new();

    /// <summary>The calls it makes.</summary>
    [Property("Script")]
    public string Script { get; set; } = string.Empty;

    /// <summary>The steps everybody may take together.</summary>
    [Property("Max steps")]
    public int MaxSteps { get; set; } = 10;

    /// <summary>How long it works itself after each call, in seconds of the test clock.</summary>
    [Property("Thinks")]
    public int Thinks { get; set; }

    /// <summary>Whether it asks for all calls at once, which the engine refuses.</summary>
    [Property("At once")]
    public bool AtOnce { get; set; }

    Port IFrameWidget.ItemOutput => ToHelpers;

    Port IFrameWidget.ResultInput => FromHelpers;

    /// <inheritdoc />
    protected override async Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        var helpers = context.Helpers!;
        if (context.Services.GetService<LeadProbe>() is { } probe)
        {
            probe.Helpers = helpers;
        }

        var budget = new CallBudget(MaxSteps, 1000);
        var calls = Script.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.Replace('@', '$').Split('|')).ToList();
        if (AtOnce)
        {
            var both = calls.Select(call => helpers.AskAsync(call[0], call[1], budget, cancellationToken)).ToList();
            var second = await Assert.ThrowsAsync<InvalidOperationException>(() => both[1]);
            context.Set(Answer, $"{(await both[0]).Value} / {second.Message}");
            return;
        }

        var (answers, labels) = (new List<string>(), new List<string>());
        foreach (var call in calls)
        {
            labels.Add(context.Sensitivity?.ToString() ?? "unknown");
            budget.UseStep();
            var result = await helpers.AskAsync(call[0], call[1], budget, cancellationToken);
            answers.Add(result.Problem is null ? $"{result.Value}" : $"problem: {result.Problem}");
            if (Thinks > 0)
            {
                ((FakeTimeProvider)context.Services.GetRequiredService<TimeProvider>()).Advance(TimeSpan.FromSeconds(Thinks));
                cancellationToken.ThrowIfCancellationRequested();
            }
        }

        labels.Add(context.Sensitivity?.ToString() ?? "unknown");
        context.Set(Answer, string.Join('\n', answers.Append($"{budget.Steps} steps, {budget.Tokens} tokens")));
        context.Set(Labels, string.Join(',', labels));
    }
}

/// <summary>Hands a test the helpers a lead got, to call them after its step.</summary>
public sealed class LeadProbe
{
    /// <summary>The helpers.</summary>
    public IFrameHelpers? Helpers { get; set; }
}

/// <summary>A helper that does one thing, for the frame of a <see cref="LeadSampleWidget"/>.</summary>
[Widget("test.helper", "Helper", "Testing")]
public sealed class HelperSampleWidget : WidgetBase, IFrameHelperWidget
{
    /// <summary>The task.</summary>
    [Input("Task")]
    public Input<string> Task { get; } = new();

    /// <summary>Something from outside the frame.</summary>
    [Input("Context", Required = false, Multiple = true)]
    public Input<string> Context { get; } = new();

    /// <summary>The answer.</summary>
    [Output("Answer")]
    public Output<string> Answer { get; } = new();

    /// <inheritdoc />
    [Property("Purpose")]
    public string? Purpose { get; set; } = "Helps";

    /// <summary>What it does.</summary>
    [Property("Does")]
    public HelperDoes Does { get; set; }

    /// <summary>How long it takes on the test clock.</summary>
    [Property("Seconds")]
    public int Seconds { get; set; }

    /// <summary>What it could call; naming one gives it the time of a loop.</summary>
    [Property("Tools")]
    public IReadOnlyList<ToolRef> Tools { get; set; } = [];

    /// <inheritdoc />
    protected override async Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        await System.Threading.Tasks.Task.Yield();
        if (Seconds > 0)
        {
            ((FakeTimeProvider)context.Services.GetRequiredService<TimeProvider>()).Advance(TimeSpan.FromSeconds(Seconds));
            cancellationToken.ThrowIfCancellationRequested();
        }

        context.Budget?.UseStep();
        context.Budget?.UseTokens(7);
        switch (Does)
        {
            case HelperDoes.Fail:
                throw new WidgetException("It broke.", "Mend it.");
            case HelperDoes.Hang:
                await System.Threading.Tasks.Task.Delay(Timeout.Infinite, cancellationToken);
                break;
            case HelperDoes.Ask:
                var answer = await context.RequestApprovalAsync(new ApprovalRequest("add_note", new Dictionary<string, string> { ["text"] = context.Get(Task)! }), cancellationToken);
                context.Set(Answer, answer.ToString());
                return;
            case HelperDoes.ReadStore:
                await using (await context.Services.GetRequiredService<IDocumentStores>().OpenReadAsync("Docs", "a.txt", cancellationToken))
                {
                }

                break;
        }

        context.Set(Answer, $"{context.Run.WidgetId} did {context.Get(Task)} ({context.Sensitivity?.ToString() ?? "unknown"}){(context.Helpers is null ? string.Empty : " and has helpers")}");
    }
}

/// <summary>What a <see cref="HelperSampleWidget"/> does.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<HelperDoes>))]
public enum HelperDoes
{
    /// <summary>Says what it did.</summary>
    Echo,

    /// <summary>Fails.</summary>
    Fail,

    /// <summary>Never ends by itself.</summary>
    Hang,

    /// <summary>Asks the user first.</summary>
    Ask,

    /// <summary>Reads a store.</summary>
    ReadStore,
}
