using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace NeuRail.Web.Client.Editor;

/// <summary>
/// One line of the <see cref="LiveTerminal"/> (R3.3): an icon and a colour for its <see cref="LineKind"/>, indented per
/// widget, and in the Developer view the trace entry's details. Lines never change once written, so it renders again
/// only when the detail level changes.
/// </summary>
public sealed partial class TerminalLine
{
    private ConsoleEntry? _rendered;
    private bool _renderedDeveloper;

    /// <summary>Gets or sets the line.</summary>
    [Parameter, EditorRequired]
    public ConsoleEntry Entry { get; set; } = default!;

    /// <summary>Gets or sets whether the Developer view is on: details show.</summary>
    [Parameter]
    public bool Developer { get; set; }

    /// <summary>Raised with the widget's id when the line is clicked, to show its step.</summary>
    [Parameter]
    public EventCallback<string> OnShowStep { get; set; }

    /// <inheritdoc />
    protected override bool ShouldRender()
    {
        if (ReferenceEquals(_rendered, Entry) && _renderedDeveloper == Developer)
        {
            return false;
        }

        _rendered = Entry;
        _renderedDeveloper = Developer;
        return true;
    }

    private string KindName => Entry.Kind.ToString().ToLowerInvariant();

    private string CssClass => Entry.Level switch
    {
        RunLevel.Error => $"line kind-{KindName} error",
        RunLevel.Warning => $"line kind-{KindName} warning",
        _ => $"line kind-{KindName}",
    };

    private string IndentStyle => $"--indent: {Math.Min(Entry.Indent, 6)}";

    /// <summary>The icon of a line's kind.</summary>
    /// <param name="kind">The kind.</param>
    /// <returns>A Material icon.</returns>
    public static string IconOf(LineKind kind) => kind switch
    {
        LineKind.Start => Icons.Material.Filled.PlayCircleOutline,
        LineKind.Finish => Icons.Material.Filled.CheckCircleOutline,
        LineKind.Fail => Icons.Material.Filled.ErrorOutline,
        LineKind.Skip => Icons.Material.Filled.Redo,
        LineKind.Item => Icons.Material.Filled.Repeat,
        LineKind.Pause => Icons.Material.Filled.PauseCircleOutline,
        LineKind.Resume => Icons.Material.Filled.FastForward,
        LineKind.Issue => Icons.Material.Filled.ReportProblem,
        LineKind.Result => Icons.Material.Filled.Output,
        LineKind.Step => Icons.Material.Filled.ChevronRight,
        LineKind.Input => Icons.Material.Filled.Login,
        LineKind.Output => Icons.Material.Filled.Logout,
        LineKind.Decision => Icons.Material.Filled.CallSplit,
        LineKind.Query => Icons.Material.Filled.Storage,
        LineKind.Warning => Icons.Material.Filled.WarningAmber,
        LineKind.NeedsYou => Icons.Material.Filled.FrontHand,
        LineKind.Info => Icons.Material.Outlined.Info,
        _ => Icons.Material.Filled.Terminal,
    };
}
