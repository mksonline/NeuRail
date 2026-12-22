using System.Globalization;
using Microsoft.AspNetCore.Components;
using NeuRail.Core.Ontology;
using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>
/// The panel beside the graph (M18.2, spec §6.3): the whole ontology, a thing or a link, in three tabs. Details are read-only
/// in this milestone. The text tab always holds the whole document, with the lines of what is selected marked and brought into
/// view; a click on a line's number selects what the line is about.
/// </summary>
public sealed partial class OntologyPanel : IDisposable
{
    /// <summary>The Details tab.</summary>
    internal const int DetailsTab = 0;

    /// <summary>The text tab.</summary>
    internal const int TextTab = 1;

    /// <summary>The problems tab.</summary>
    internal const int ProblemsTab = 2;

    private const int MaxBack = 20;

    private readonly List<OntologySelection> _back = [];
    private OntologySelection _shown = OntologySelection.Whole;
    private OntologySpan? _focus;
    private bool _textOpened;
    private int _tab;
    private bool _checking;
    private string? _checkProblem;

    /// <summary>The editor's state.</summary>
    [Parameter]
    [EditorRequired]
    public OntologyEditorModel Model { get; set; } = default!;

    /// <summary>The picture the graph shows.</summary>
    [Parameter]
    [EditorRequired]
    public OntologyPicture Picture { get; set; } = default!;

    /// <summary>What is selected.</summary>
    [Parameter]
    public OntologySelection Selection { get; set; } = OntologySelection.Whole;

    /// <summary>Raised when someone selects something in the panel.</summary>
    [Parameter]
    public EventCallback<OntologySelection> SelectionChanged { get; set; }

    /// <summary>Raised when someone asks where the selection is on the graph.</summary>
    [Parameter]
    public EventCallback<OntologySelection> Located { get; set; }

    /// <summary>The ontology's id, for Check on data.</summary>
    [Parameter]
    public Guid OntologyId { get; set; }

    /// <summary>What the last Check on data found; <see langword="null"/> before the first.</summary>
    [Parameter]
    public OntologySampleReport? Report { get; set; }

    /// <summary>Raised after a Check on data.</summary>
    [Parameter]
    public EventCallback<OntologySampleReport?> ReportChanged { get; set; }

    /// <summary>Whether the page is busy.</summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>Raised after the text changed and was checked.</summary>
    [Parameter]
    public EventCallback Changed { get; set; }

    [Inject]
    private IOntologyApi Ontologies { get; set; } = default!;

    [Inject]
    private UserPreferencesState Preferences { get; set; } = default!;

    // The text is built when its tab first opens and then stays, with what was typed: thousands of lines take a second or more.
    private int Tab
    {
        get => _tab;
        set
        {
            _tab = value;
            _textOpened |= value == TextTab;
        }
    }

    private OntologyDocument? Document => Picture.Document;

    private OntologyGraph? Graph => Picture.Graph;

    private GraphNode? Node => Selection.Kind == OntologySelectionKind.Thing ? Graph?.Nodes.FirstOrDefault(node => node.Thing == Selection.Thing) : null;

    private string Heading => Selection.Kind switch
    {
        OntologySelectionKind.Thing or OntologySelectionKind.IsA => Selection.Thing!,
        OntologySelectionKind.Link => $"{Selection.Thing}: {OntologyNames.Words(Selection.Link!)}",
        _ => "The whole ontology",
    };

    private IReadOnlyList<OntologyProblem> Shown => Selection.Kind == OntologySelectionKind.None || Picture.IsStale || Graph is null ? Model.Problems : [.. Graph.ProblemsOf(Selection)];

    private int Elsewhere => Model.Problems.Count - Shown.Count;

    private string ElsewhereText => $"{OntologyGraph.Count(Elsewhere, "problem")} elsewhere";

    // The dot says there are problems on something else; the button under the list says how many.
    private string ProblemsTitle => string.Create(CultureInfo.InvariantCulture, $"Problems {Shown.Count}{(Elsewhere > 0 ? " •" : string.Empty)}");

    private IReadOnlyList<IGrouping<string, OntologyProblem>> Groups
    {
        get
        {
            var parts = Selection.Kind == OntologySelectionKind.None && Document is not null && !Picture.IsStale ? new OntologyParts(Document) : null;
            return [.. Shown.GroupBy(problem => parts?.At(problem.Issue.Path) switch
            {
                [{ Kind: OntologySelectionKind.Link } link, ..] => $"{link.Thing}: {OntologyNames.Words(link.Link!)}",
                [var thing, ..] => thing.Thing!,
                _ => string.Empty,
            })];
        }
    }

    /// <summary>Stops following preference changes.</summary>
    public void Dispose() => Preferences.Changed -= OnPreferencesChanged;

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        // The dots are the circles' colours, which differ per theme.
        Preferences.Changed += OnPreferencesChanged;
        Tab = Model.Document is null ? TextTab : DetailsTab;
    }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        if (Selection == _shown)
        {
            return;
        }

        _back.Add(_shown);
        if (_back.Count > MaxBack)
        {
            _back.RemoveAt(0);
        }

        Show();
    }

    private void Show()
    {
        _shown = Selection;
        _focus = Picture.IsStale ? null : Selection.Kind switch
        {
            OntologySelectionKind.Thing => Lines($"classes.{Selection.Thing}"),
            OntologySelectionKind.Link => Lines(Document!.Slots.ContainsKey(Selection.Link!) ? $"slots.{Selection.Link}" : $"classes.{Selection.Thing}.slot_usage.{Selection.Link}"),
            OntologySelectionKind.IsA => Lines($"classes.{Selection.Thing}.is_a"),
            _ => null,
        };
        if (Selection.Kind == OntologySelectionKind.IsA)
        {
            Tab = TextTab;
        }
    }

    // From the part's name to its last line. YAML ends a block where the next one starts, so a part that ends before the
    // first character of a line doesn't have that line.
    private OntologySpan? Lines(string path) =>
        Model.Positions.FindKey(path) is { } key && Model.Positions.Find(path) is { } value
            ? key with { EndLine = Math.Max(key.Line, value.EndLine > value.Line && Starts(value) ? value.EndLine - 1 : value.EndLine), EndColumn = value.EndColumn }
            : null;

    private bool Starts(OntologySpan span)
    {
        var lines = Model.Text.Split('\n');
        return span.EndLine > lines.Length || string.IsNullOrWhiteSpace(lines[span.EndLine - 1][..Math.Clamp(span.EndColumn - 1, 0, lines[span.EndLine - 1].Length)]);
    }

    private async Task BackAsync()
    {
        while (_back.Count > 0)
        {
            var before = _back[^1];
            _back.RemoveAt(_back.Count - 1);
            if (before != Selection && Document is { } document && before.IsIn(document))
            {
                // Going back isn't a step to come back from.
                (Selection, _shown) = (before, before);
                Show();
                await SelectionChanged.InvokeAsync(before);
                return;
            }
        }
    }

    private Task LineClickedAsync(int line) =>
        Document is { } document && !Picture.IsStale && new OntologyParts(document).At(Model.Positions.PathAt(line)) is [var part, ..]
            ? SelectionChanged.InvokeAsync(part)
            : Task.CompletedTask;

    private async Task ChooseAsync(OntologyProblem problem)
    {
        if (Document is { } document && !Picture.IsStale && new OntologyParts(document).At(problem.Issue.Path) is [var part, ..])
        {
            await SelectionChanged.InvokeAsync(part);
            await Located.InvokeAsync(part);
        }
        else if (problem.Span is { } span)
        {
            _focus = span;
            Tab = TextTab;
        }
    }

    private async Task CheckAsync()
    {
        (_checking, _checkProblem) = (true, null);
        try
        {
            await ReportChanged.InvokeAsync(await Ontologies.CheckOntologySamplesAsync(OntologyId, new OntologySampleDto(Model.Text, Model.Format), CancellationToken.None));
        }
        catch (ApiException exception)
        {
            _checkProblem = exception.Explanation;
        }
        finally
        {
            _checking = false;
        }
    }

    private void OnPreferencesChanged() => _ = InvokeAsync(StateHasChanged);

    private string DotStyle(string thing) =>
        $"--thing:{ThingColours.Fill(Picture.Layout.Things.GetValueOrDefault(thing)?.Colour ?? 0, Preferences.Current.Theme == ThemeMode.Dark)}";
}
