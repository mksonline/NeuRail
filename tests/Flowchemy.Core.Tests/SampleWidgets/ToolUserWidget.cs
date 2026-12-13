using Flowchemy.Core.Widgets;

namespace Flowchemy.Core.Tests.SampleWidgets;

/// <summary>A widget with a tool property and requirements, for the M7 Core additions.</summary>
[Widget("test.tool-user", "Tool User", "Testing")]
[Requires("python", MinVersion = "3.10", Purpose = "Runs scripts.", Alternative = "Use PowerShell.")]
[Requires("ocr", Optional = true)]
public sealed class ToolUserWidget : WidgetBase
{
    [Property("Tool", Required = true)]
    public ToolRef Tool { get; set; }

    [Property("Folder", Editor = Editors.Path)]
    public string Folder { get; set; } = string.Empty;

    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken) => Task.CompletedTask;
}
