using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using NeuRail.Core.Ontology;
using NeuRail.Core.Validation;
using NeuRail.Web.Client.Editor;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>
/// The ontology text editor: YAML or JSON in a monospace textarea with line numbers, problems underlined in place and
/// marked in the gutter. Typing is checked after a short pause, with the same Core validator the server runs.
/// </summary>
public sealed partial class OntologyTextEditor : IAsyncDisposable
{
    private IJSObjectReference? _module;
    private OntologySpan? _revealed;
    private CancellationTokenSource? _pause;
    private string _value = string.Empty;
    private string _shown = string.Empty;
    private IReadOnlyList<IReadOnlyList<OntologyTextPiece>> _lines = [];
    private Dictionary<int, IssueSeverity> _marks = [];

    /// <summary>The editor's state.</summary>
    [Parameter]
    [EditorRequired]
    public OntologyEditorModel Model { get; set; } = default!;

    /// <summary>Raised after the text was checked, so the page can show the problems and the unsaved state.</summary>
    [Parameter]
    public EventCallback Checked { get; set; }

    /// <summary>The textarea's id.</summary>
    [Parameter]
    public string Id { get; set; } = "ontology-text";

    /// <summary>The textarea's accessible name.</summary>
    [Parameter]
    public string Label { get; set; } = "Ontology text";

    /// <summary>The id of the problems list, which describes the text.</summary>
    [Parameter]
    public string? DescribedBy { get; set; }

    /// <summary>Whether the text can't be changed now.</summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>How long typing must pause before the text is checked.</summary>
    [Parameter]
    public TimeSpan Pause { get; set; } = TimeSpan.FromMilliseconds(250);

    /// <summary>The lines to mark in the gutter and bring into view, such as those of what is selected on the graph.</summary>
    [Parameter]
    public OntologySpan? Focus { get; set; }

    /// <summary>Whether the text is on screen; one in a tab that isn't open brings nothing into view until it is.</summary>
    [Parameter]
    public bool OnScreen { get; set; } = true;

    /// <summary>Raised when someone clicks a line's number.</summary>
    [Parameter]
    public EventCallback<int> LineClicked { get; set; }

    [Inject]
    private IJSRuntime JS { get; set; } = default!;

    private int Rows => Math.Max(_lines.Count + 1, 12);

    private int Columns => Math.Max(_lines.Count == 0 ? 0 : _lines.Max(line => line.Sum(piece => piece.Text.Length)) + 2, 60);

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        _pause?.Cancel();
        _pause?.Dispose();
        try
        {
            if (_module is not null)
            {
                await _module.DisposeAsync();
            }
        }
        catch (JSDisconnectedException)
        {
            // The page is gone.
        }
    }

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (Focus is null)
        {
            _revealed = null;
        }
        else if (OnScreen && Focus != _revealed)
        {
            _revealed = Focus;
            _module ??= await JS.InvokeAsync<IJSObjectReference>("import", WorkflowCanvas.ModulePath);
            await _module.InvokeVoidAsync("reveal", $"{Id}-focus");
        }
    }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        // The model's text changed outside the editor (load, switch, reset, discard): show it.
        if (!string.Equals(Model.Text, _shown, StringComparison.Ordinal))
        {
            _value = Model.Text;
            Refresh();
        }
    }

    internal static string SeverityClass(IssueSeverity severity) => severity switch
    {
        IssueSeverity.Error => "error",
        IssueSeverity.Warning => "warning",
        _ => "info",
    };

    private string GutterClass(int line) =>
        $"line{(_marks.TryGetValue(line, out var severity) ? $" marked {SeverityClass(severity)}" : string.Empty)}{(Focus is { } focus && line >= focus.Line && line <= focus.EndLine ? " chosen" : string.Empty)}";

    private async Task OnInputAsync(ChangeEventArgs args)
    {
        _value = args.Value as string ?? string.Empty;
        _pause?.Cancel();
        _pause?.Dispose();
        _pause = new CancellationTokenSource();
        var token = _pause.Token;
        try
        {
            await Task.Delay(Pause, token);
        }
        catch (TaskCanceledException)
        {
            return;
        }

        await ReadAsync();
    }

    // Leaving the text ends the pause: what was typed counts before a click elsewhere does its work. What is typed next is
    // another step.
    private async Task OnLeftAsync()
    {
        _pause?.Cancel();
        if (!string.Equals(_value, Model.Text, StringComparison.Ordinal))
        {
            await ReadAsync();
        }

        Model.EndTyping();
    }

    private Task ReadAsync()
    {
        Model.Edit(_value);
        Refresh();
        return Checked.InvokeAsync();
    }

    private void Refresh()
    {
        _shown = Model.Text;
        _lines = Model.Lines();
        _marks = Model.Problems
            .Where(problem => problem.Span is not null)
            .GroupBy(problem => problem.Span!.Value.Line)
            .ToDictionary(group => group.Key, group => group.Max(problem => problem.Issue.Severity));
    }
}
