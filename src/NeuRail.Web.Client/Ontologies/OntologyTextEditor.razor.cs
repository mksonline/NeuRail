using Microsoft.AspNetCore.Components;
using NeuRail.Core.Validation;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>
/// The ontology text editor: YAML or JSON in a monospace textarea with line numbers, problems underlined in place and
/// marked in the gutter. Typing is checked after a short pause, with the same Core validator the server runs.
/// </summary>
public sealed partial class OntologyTextEditor : IDisposable
{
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

    private int Rows => Math.Max(_lines.Count + 1, 12);

    private int Columns => Math.Max(_lines.Count == 0 ? 0 : _lines.Max(line => line.Sum(piece => piece.Text.Length)) + 2, 60);

    /// <inheritdoc />
    public void Dispose()
    {
        _pause?.Cancel();
        _pause?.Dispose();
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

    private string GutterClass(int line) => _marks.TryGetValue(line, out var severity) ? $"line marked {SeverityClass(severity)}" : "line";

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

        Model.Edit(_value);
        Refresh();
        await Checked.InvokeAsync();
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
