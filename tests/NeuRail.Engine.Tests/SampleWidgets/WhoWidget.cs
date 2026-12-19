using NeuRail.Core.Widgets;

namespace NeuRail.Engine.Tests.SampleWidgets;

/// <summary>Publishes where it runs: "workspace/widget id", plus the <see cref="Uri"/> service when there is one.</summary>
[Widget("test.who", "Who", "Testing")]
public sealed class WhoWidget : WidgetBase
{
    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        var service = context.Services.GetService(typeof(Uri));
        context.Publish($"{context.Run.WorkspaceId}/{context.Run.WidgetId} {service}".TrimEnd());
        return Task.CompletedTask;
    }
}
