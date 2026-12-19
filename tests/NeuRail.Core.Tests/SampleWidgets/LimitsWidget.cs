using NeuRail.Core.Widgets;

namespace NeuRail.Core.Tests.SampleWidgets;

/// <summary>One-sided ranges, a long, dictionary interfaces and required references.</summary>
[Widget("test.limits", "Limits", "Testing")]
public sealed class LimitsWidget : WidgetBase
{
    [Property("At least one", Min = 1, Required = true)]
    public int AtLeastOne { get; set; } = 1;

    [Property("At most ten", Max = 10)]
    public double AtMostTen { get; set; } = 5;

    [Property("Big number")]
    public long BigNumber { get; set; } = 5_000_000_000;

    [Property("Tags", Required = true)]
    public IReadOnlyDictionary<string, string> Tags { get; set; } = new Dictionary<string, string> { ["kind"] = "test" };

    [Property("Headers")]
    public IDictionary<string, string>? Headers { get; set; }

    [Property("Source", Required = true)]
    public FileRef Source { get; set; } = new("file-1", "sample.md");

    [Property("Notes", Required = true)]
    public string Notes { get; set; } = "Some notes";

    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken) => Task.CompletedTask;
}
