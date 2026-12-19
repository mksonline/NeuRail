using NeuRail.Core.Widgets;

namespace NeuRail.Engine.Tests.SampleWidgets;

/// <summary>Stands in for a widget that sends a key to a server: it echoes what it would send, so redaction shows.</summary>
[Widget("test.call", "Call", "Testing")]
public sealed class CallWidget : WidgetBase
{
    [Input("In", Required = false)]
    public Input<string> In { get; } = new();

    [Output("Text")]
    public Output<string> Text { get; } = new();

    [Property("Url")]
    public string Url { get; set; } = "https://api.example.com/v1";

    [Property("Token", SendsToServer = true, TargetHostProperty = nameof(Url))]
    public string Token { get; set; } = string.Empty;

    [Property("Anywhere", SendsToServer = true)]
    public string Anywhere { get; set; } = string.Empty;

    [Property("Note")]
    public string Note { get; set; } = string.Empty;

    [Property("Headers")]
    public Dictionary<string, string> Headers { get; set; } = [];

    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        var text = $"{Url}|{Token}|{Anywhere}|{Note}|{string.Join(",", Headers.Select(pair => $"{pair.Key}={pair.Value}"))}";
        context.Set(Text, text);
        context.Publish(text);
        return Task.CompletedTask;
    }
}
