using NeuRail.Core.Widgets;

namespace NeuRail.Core.Tests.SampleWidgets;

/// <summary>A widget with the fields the editor's pickers serve (R1.49, R1.50): a header, a store and an expression.</summary>
[Widget("test.reference-fields", "Reference fields", "Testing")]
public sealed class ReferenceFieldsWidget : WidgetBase
{
    [Property("Authorization", SendsToServer = true)]
    public string? Authorization { get; set; }

    [Property("Store", Editor = Editors.Store)]
    public string? Store { get; set; }

    [Property("Path")]
    public string? Path { get; set; }

    [Property("Total", Editor = Editors.Expression)]
    public string? Total { get; set; }

    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken) => Task.CompletedTask;
}
