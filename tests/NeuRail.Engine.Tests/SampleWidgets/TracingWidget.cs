using NeuRail.Core.Widgets;

namespace NeuRail.Engine.Tests.SampleWidgets;

/// <summary>Raises a number of trace entries and passes a checkpoint (DEC-070), for the runner's cap and redaction.</summary>
[Widget("test.tracing", "Tracing", "Testing")]
public sealed class TracingWidget : WidgetBase
{
    /// <summary>The text out.</summary>
    [Output("Text")]
    public Output<string> Text { get; } = new();

    /// <summary>How many entries to raise.</summary>
    [Property("Count")]
    public int Count { get; set; } = 1;

    /// <summary>A key the entries mention.</summary>
    [Property("Token", SendsToServer = true)]
    public string Token { get; set; } = string.Empty;

    /// <inheritdoc />
    protected override async Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        await CheckpointAsync(context, "before-call", cancellationToken);
        for (var i = 0; i < Count; i++)
        {
            Trace(context, TraceKind.Step, $"Step {i} with {Token}.");
        }

        context.Set(Text, "done");
    }
}
