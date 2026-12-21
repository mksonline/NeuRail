using NeuRail.Core.Widgets;

namespace NeuRail.Engine.Tests.SampleWidgets;

/// <summary>Sends its query's text and the parameters bound beside it, as <c>text | p1=value, …</c>.</summary>
[Widget("test.query", "Query", "Testing")]
public sealed class QueryWidget : WidgetBase
{
    [Output("Text")]
    public Output<string> Text { get; } = new();

    [Property("Query")]
    public QueryText? Query { get; set; }

    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        var parameters = Query?.Parameters.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => $"{pair.Key}={pair.Value}") ?? [];
        context.Set(Text, $"{Query?.Text} | {string.Join(", ", parameters)}");
        return Task.CompletedTask;
    }
}
