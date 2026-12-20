using NeuRail.Core.Artifacts;
using NeuRail.Core.Widgets;

namespace NeuRail.Core.Tests.SampleWidgets;

/// <summary>A widget that takes corrections to its guesses (DEC-093), for the overrides property kind.</summary>
[Widget("test.corrected", "Corrected", "Testing")]
public sealed class CorrectedWidget : WidgetBase
{
    [Property("Corrections", Group = PropertyGroup.Advanced)]
    public IReadOnlyList<Override> Overrides { get; set; } = [];

    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken) => Task.CompletedTask;
}
