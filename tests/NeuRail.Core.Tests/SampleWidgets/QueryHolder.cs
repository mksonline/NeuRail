using NeuRail.Core.Widgets;

namespace NeuRail.Core.Tests.SampleWidgets;

/// <summary>A widget with a query property (C4) and a text property, for <c>QueryTextTests</c>.</summary>
[Widget("test.query-holder", "Query holder", "Testing")]
public sealed class QueryHolder : WidgetBase
{
    [Property("Query")]
    public QueryText? Query { get; set; }

    [Property("Note")]
    public string? Note { get; set; }

    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken) => Task.CompletedTask;
}
