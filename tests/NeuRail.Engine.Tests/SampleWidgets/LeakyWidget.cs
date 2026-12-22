using NeuRail.Core.Widgets;

namespace NeuRail.Engine.Tests.SampleWidgets;

/// <summary>A careless widget: it copies the key it was given into its output, its trace, its log and its error, then fails.</summary>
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
        context.Logger.Log(Microsoft.Extensions.Logging.LogLevel.Warning, new Microsoft.Extensions.Logging.EventId(9001), Token, null, static (token, _) => $"Calling with {token}.");
        context.Logger.Log(Microsoft.Extensions.Logging.LogLevel.Warning, new Microsoft.Extensions.Logging.EventId(9002), Url, new InvalidOperationException($"Refused {Token}"), static (url, _) => $"Call to {url} failed.");
        throw new WidgetException($"The server refused {Token}.", $"Check {Token}.");
    }
}
