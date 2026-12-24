using NeuRail.Core.Artifacts;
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

    /// <summary>The most artifact ids per role the Simple view lists; the Developer view lists them all.</summary>
    public const int SimpleIdsPerRole = 6;

    private static readonly (string Key, string Icon)[] Roles =
        [(ArtifactTrace.Reused, "♻"), (ArtifactTrace.Produced, "●"), (ArtifactTrace.Read, "↧"), (ArtifactTrace.Override, "✎")];

    /// <summary>Gets or sets the editor's shared state, to open an artifact from its line; without it the ids are plain text.</summary>
    [CascadingParameter]
    public EditorSession? Session { get; set; }

    /// <summary>Raised with the widget's id when the line is clicked, to show its step.</summary>
    [Parameter]
    public EventCallback<string> OnShowStep { get; set; }

    // An issue's line opens its field, port, link or frame too (R7.12).
    private async Task ShowAsync()
    {
        if (Entry.WidgetId is { } widgetId)
        {
            await OnShowStep.InvokeAsync(widgetId);
        }

        if (Entry.Target is { } target)
        {
            Session?.Show(target);
        }
    }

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

    /// <summary>
    /// The artifact lines under a step (R3.17): ♻ reused, ● produced, ↧ read, each an artifact id that opens it, and ✎ the
    /// corrections applied. The Simple view lists up to <see cref="SimpleIdsPerRole"/> per role.
    /// </summary>
    public IReadOnlyList<(string Icon, string Text, string? Id)> ArtifactLines
    {
        get
        {
            if (Entry.Details is not { Count: > 0 } details)
            {
                return [];
            }

            var lines = new List<(string, string, string?)>();
            foreach (var (key, icon) in Roles)
            {
                var values = ArtifactTrace.Lines(details.GetValueOrDefault(key));
                var shown = Developer ? values.Count : Math.Min(values.Count, SimpleIdsPerRole);
                lines.AddRange(values.Take(shown).Select(value => (icon, value, key == ArtifactTrace.Override ? null : value)));
                if (shown < values.Count)
                {
                    lines.Add((icon, $"… and {values.Count - shown} more", null));
                }
            }

            return lines;
        }
    }

    private IReadOnlyList<KeyValuePair<string, string>> OtherDetails =>
        [.. Entry.Details?.Where(detail => !detail.Key.StartsWith(ArtifactTrace.Prefix, StringComparison.Ordinal)) ?? []];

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
        LineKind.Call => Icons.Material.Filled.Build,
        LineKind.CallResult => Icons.Material.Filled.Reply,
        LineKind.NeedsYou => Icons.Material.Filled.FrontHand,
        LineKind.Info => Icons.Material.Outlined.Info,
        _ => Icons.Material.Filled.Terminal,
    };
}
