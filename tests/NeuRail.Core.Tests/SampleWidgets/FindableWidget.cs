using NeuRail.Core.Widgets;

namespace NeuRail.Core.Tests.SampleWidgets;

/// <summary>A widget with keywords, an audience and a category of its own (R4.18, R4.20).</summary>
[Widget("test.findable", "Findable", "My Package", Keywords = " excel, xlsx ,, sql server, Excel", Audience = WidgetAudience.Expert)]
public sealed class FindableWidget : WidgetBase
{
    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken) => Task.CompletedTask;
}
