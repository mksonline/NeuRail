using NeuRail.Core.Widgets;

namespace NeuRail.Engine.Tests.SampleWidgets;

/// <summary>A careless widget: it copies the key it was given into its output and its error, then fails.</summary>
[Widget("test.leaky", "Leaky", "Testing")]
public sealed class LeakyWidget : WidgetBase
{
    [Output("Text")]
    public Output<string> Text { get; } = new();

    [Property("Url")]
    public string Url { get; set; } = "https://api.example.com/v1";

    [Property("Token", SendsToServer = true, TargetHostProperty = nameof(Url))]
    public string Token { get; set; } = string.Empty;

    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        context.Set(Text, $"sent {Token}");
        Trace(context, TraceKind.Query, $"Calling with {Token}.", new Dictionary<string, string> { ["token"] = Token });
        throw new WidgetException($"The server refused {Token}.", $"Check {Token}.");
    }
}
