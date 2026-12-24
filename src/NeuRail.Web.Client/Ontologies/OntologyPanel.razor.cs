using System.Globalization;
using Microsoft.AspNetCore.Components;
using NeuRail.Core.Ontology;
using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>
/// The panel beside the graph (spec §6.3): the whole ontology, a thing or a link, in three tabs, each edited in place. The text tab
/// always holds the whole document, with the lines of what is selected marked and brought into view; a click on a line's
/// number selects what the line is about.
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
    private bool _changes;
    private bool _following;
    private bool _asking;
    private int _fresh;
    private string? _formatProblem;
    private int _tab;
    private bool _checking;
    private string? _checkProblem;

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

    /// <summary>Whether everything it found still holds after the edits since.</summary>
    [Parameter]
    public bool ReportHolds { get; set; }

    /// <summary>Raised after a Check on data.</summary>
    [Parameter]
    public EventCallback<OntologySampleReport?> ReportChanged { get; set; }

    /// <summary>The link drawn a moment ago, whose wording takes the caret.</summary>
    [Parameter]
    public OntologySelection? New { get; set; }

    /// <summary>What Chat would do with the question being tried; <see langword="null"/> without one.</summary>
    [Parameter]
    public QuestionPreview? Preview { get; set; }

    /// <summary>Raised when someone is done with the question.</summary>
    [Parameter]
    public EventCallback QuestionEnded { get; set; }

    /// <summary>The thing the graph shows with only its neighbours.</summary>
    [Parameter]
    public string? Focused { get; set; }

    /// <summary>Raised when someone focuses on a thing or stops.</summary>
    [Parameter]
    public EventCallback<string?> FocusedChanged { get; set; }

    /// <summary>Raised when someone accepts or dismisses a suggestion.</summary>
    [Parameter]
    public EventCallback<GraphAnswer> Answered { get; set; }

    /// <summary>Raised when someone accepts every suggestion.</summary>
    [Parameter]
    public EventCallback AcceptAll { get; set; }

    /// <summary>Raised when a detail is dragged out of the panel, and with <see langword="null"/> when it is let go.</summary>
    [Parameter]
    public EventCallback<DraggedDetail?> Dragged { get; set; }

    /// <summary>Whether the panel is wide, for the text.</summary>
    [Parameter]
    public bool Wide { get; set; }

    /// <summary>Raised when someone makes it wider or narrower.</summary>
    [Parameter]
    public EventCallback<bool> WideChanged { get; set; }

    /// <summary>Whether it opens on the text.</summary>
    [Parameter]
    public bool StartsWithText { get; set; }

    /// <summary>The ontology's name.</summary>
    [Parameter]
    public string? Name { get; set; }

    /// <summary>Changes the name and says why it can't.</summary>
    [Parameter]
    public Func<string, Task<string?>>? NameChanged { get; set; }

    /// <summary>What the ontology is about.</summary>
    [Parameter]
    public string? Description { get; set; }

    /// <summary>Raised when the description changed.</summary>
    [Parameter]
    public EventCallback<string> DescriptionChanged { get; set; }

    /// <summary>Raised when someone wants to add a source.</summary>
    [Parameter]
    public EventCallback AddSource { get; set; }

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

    // What doesn't read can't be edited here: the picture is of an earlier text.
    private bool CantEdit => Disabled || Model.Document is null;

    private OntologyGraph? Graph => Picture.Graph;

    private GraphNode? Node => Selection.Kind == OntologySelectionKind.Thing ? Graph?.Nodes.FirstOrDefault(node => node.Thing == Selection.Thing) : null;

    // The question has the panel until someone selects something.
    private QuestionPreview? Asked => Selection.Kind == OntologySelectionKind.None ? Preview : null;

    private string Heading => Asked is not null ? "What Chat would do" : Selection.Kind switch
    {
        OntologySelectionKind.Thing or OntologySelectionKind.IsA => Selection.Thing!,
        OntologySelectionKind.Link => $"{Selection.Thing}: {OntologyNames.Words(Selection.Link!)}",
        _ => Model.IsSource ? "Everything here" : "The whole ontology",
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
        Tab = StartsWithText || Model.Document is null ? TextTab : DetailsTab;
    }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        if (Asked is not null != _asking)
        {
            _asking = !_asking;
            _fresh++;
            Tab = _asking ? DetailsTab : Tab;
        }

        var following = _following;
        _following = false;
        if (Selection == _shown)
        {
            return;
        }

        // An edit that gave the selection another name: the same thing, so what is open in the panel stays open.
        var renamed = following && Selection.Kind == _shown.Kind && Document is { } document && !_shown.IsIn(document);
        if (!renamed)
        {
            _fresh++;
            _back.Add(_shown);
            if (_back.Count > MaxBack)
            {
                _back.RemoveAt(0);
            }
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
                _fresh++;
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

    // The page answers a change by giving the panel its parameters again, which is where the mark is read and taken off.
    private Task FollowAsync(OntologySelection? selection)
    {
        _following = true;
        return Changed.InvokeAsync(selection);
    }

    private Task FollowTextAsync() => Changed.InvokeAsync(null);

    private string Pressed(OntologyFormat format) => Model.Format == format ? "true" : "false";

    private Task SwitchAsync(OntologyFormat format)
    {
        _formatProblem = Model.SwitchTo(format) ? null : "Fix the errors first: the text has to read before it can be shown in another format.";
        return Changed.InvokeAsync(null);
    }

    private Task<bool> ShowChangesAsync(bool on)
    {
        _changes = on;
        StateHasChanged();
        return Task.FromResult(true);
    }

    private Task ResetAsync(string thing) => Model.Reset(OntologyScope.ForThing(thing)) ? Changed.InvokeAsync(null) : Task.CompletedTask;

    private async Task<OntologySampleReport?> CheckAsync()
    {
        (_checking, _checkProblem) = (true, null);
        StateHasChanged();
        try
        {
            var report = await Ontologies.CheckOntologySamplesAsync(OntologyId, new OntologySampleDto(Model.Text, Model.Format), CancellationToken.None);
            await ReportChanged.InvokeAsync(report);
            return report;
        }
        catch (ApiException exception)
        {
            _checkProblem = exception.Explanation;
            return null;
        }
        finally
        {
            _checking = false;
            StateHasChanged();
        }
    }

    private void OnPreferencesChanged() => _ = InvokeAsync(StateHasChanged);

    private string DotStyle(string thing) =>
        $"--thing:{ThingColours.Fill(Picture.Layout.Things.GetValueOrDefault(thing)?.Colour ?? 0, Preferences.Current.Theme == ThemeMode.Dark)}";
}
