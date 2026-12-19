using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using NeuRail.Core.Ontology;
using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>
/// The Data Map's Simple view (spec §5.2, §5.3a, §6): the ontology's things as cards in their sources' columns, links as
/// curves that read as sentences, drafts faded until confirmed. A user renames and describes cards in place, drags from
/// a card's link handle to another card (or uses the handle's button from the keyboard) to open the sentence builder,
/// checks a link's match on real data and confirms it; Peek shows a few rows with Confidential details masked. Edit by
/// typing proposes changes from plain sentences, and Try a question lights the cards a question touches. Every edit goes
/// through <see cref="OntologyEditorModel.Apply"/>, so the text view and Undo see it at once.
/// </summary>
public sealed partial class OntologyMapView
{
    private DragState? _drag;
    private LinkBuilder? _builder;
    private PeekState? _peek;
    private OntologySampleReport? _report;
    private QuestionPreview? _preview;
    private string? _question;
    private string? _renaming;
    private string _renameText = string.Empty;
    private string? _describing;
    private (string Thing, string Detail)? _lowering;
    private string _lowerReason = string.Empty;
    private string _describeText = string.Empty;
    private string? _why;
    private string? _command;
    private string? _commandProblem;
    private bool _checking;
    private readonly List<OntologyProposal> _proposals = [];

    // Cached per document, so a pointer move doesn't lay the map out again.
    private OntologyDocument? _laidOut;
    private IReadOnlyList<MapCard> _cards = [];
    private IReadOnlyList<MapCurve> _curves = [];
    private Dictionary<string, List<(string Name, bool Confidential)>> _details = [];

    /// <summary>The editor's state, shared with the text view.</summary>
    [Parameter]
    [EditorRequired]
    public OntologyEditorModel Model { get; set; } = default!;

    /// <summary>The ontology's id, for the sample checks, Peek and the helper model.</summary>
    [Parameter]
    public Guid OntologyId { get; set; }

    /// <summary>The workspace's assistants, for the helper model.</summary>
    [Parameter]
    public IReadOnlyList<string> Assistants { get; set; } = [];

    /// <summary>Whether the page is busy.</summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>Raised after the map changed the document.</summary>
    [Parameter]
    public EventCallback Changed { get; set; }

    /// <summary>Gets or sets the helper model's assistant, if one is chosen.</summary>
    [Parameter]
    public string? Helper { get; set; }

    /// <summary>Raised when the user picks another helper model.</summary>
    [Parameter]
    public EventCallback<string?> HelperChanged { get; set; }

    [Inject]
    private IOntologyApi Ontologies { get; set; } = default!;

    private OntologyDocument? Document => Model.Document;

    private IReadOnlyList<MapCard> Cards
    {
        get
        {
            LayOut();
            return _cards;
        }
    }

    private IReadOnlyList<MapCurve> Curves
    {
        get
        {
            LayOut();
            return _curves;
        }
    }

    private double Width => MapLayout.Size(Cards).Width;

    private double Height => MapLayout.Size(Cards).Height;

    private string CanvasStyle => Css($"width:{Width:0}px;height:{Height:0}px");

    private string CommandHint => OntologyCommands.Examples[0];

    private string? Question
    {
        get => _question;
        set
        {
            _question = value;
            _preview = Document is null ? null : QuestionPreview.Of(Document, value);
        }
    }

    private int Confirmed => Document?.Classes.Values.Count(thing => thing.IsConfirmed) ?? 0;

    private int Total => Document?.Classes.Count ?? 0;

    private string CoverageText => Total == 0
        ? "Nothing described yet"
        : string.Create(CultureInfo.InvariantCulture, $"Chat understands {Confirmed} of {Total} {(Total == 1 ? "thing" : "things")}");

    private string RingStyle => Css($"stroke-dasharray:{(Total == 0 ? 0 : 97.4 * Confirmed / Total):0.#} 97.4");

    // Things NeuRail suggested that the map doesn't have (blue, "new in source").
    private IReadOnlyList<string> Fresh => Document is null || Model.Suggested is null
        ? []
        : [.. Model.Suggested.Classes.Keys.Where(name => !Document.Classes.ContainsKey(name) && !Document.Classes.Values.Any(thing => SameHome(thing, Model.Suggested.Classes[name])))];

    // Things the saved document has and the map doesn't (struck through, red).
    private IReadOnlyList<string> Removed => Document is null || Model.SavedDocument is not { } saved
        ? []
        : [.. saved.Classes.Keys.Where(name => !Document.Classes.ContainsKey(name) && !Document.Classes.Values.Any(thing => SameHome(thing, saved.Classes[name])))];

    /// <summary>A link as a sentence: "Invoice belongs to · one Customer".</summary>
    /// <param name="link">The link.</param>
    /// <returns>The sentence.</returns>
    internal static string LinkSentence(MapLink link) =>
        $"{link.Thing} belongs to {(link.Cardinality == LinkCardinality.Many ? "many" : "one")} {link.Target}";

    /// <summary>A share as a whole percentage, such as <c>97%</c>.</summary>
    /// <param name="share">The share, from 0 to 1.</param>
    /// <returns>The text.</returns>
    internal static string Percent(double share) => string.Create(CultureInfo.InvariantCulture, $"{Math.Round(share * 100):0}%");

    private static string Css(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    private static bool SameHome(OntologyClass a, OntologyClass b) =>
        a.Annotation(OntologyAnnotations.Table) is { } table && string.Equals(table, b.Annotation(OntologyAnnotations.Table), StringComparison.OrdinalIgnoreCase)
        && string.Equals(a.Annotation(OntologyAnnotations.Source), b.Annotation(OntologyAnnotations.Source), StringComparison.OrdinalIgnoreCase);

    private static string CardStyle(MapCard card) => Css($"left:{card.X:0}px;top:{card.Y:0}px;width:{MapCard.Width:0}px;height:{MapCard.Height:0}px");

    private static string ChipStyle(MapCard card) => Css($"--chip-hue:{card.Hue}");

    private static string PillStyle(MapCurve curve) => Css($"left:{curve.LabelX:0}px;top:{curve.LabelY:0}px");

    private static string ChangeText(OntologyChangeKind kind) => kind == OntologyChangeKind.Added ? "Added since you saved" : "Changed since you saved";

    private void LayOut()
    {
        if (ReferenceEquals(_laidOut, Document))
        {
            return;
        }

        _laidOut = Document;
        if (Document is null)
        {
            (_cards, _curves, _details) = ([], [], []);
            return;
        }

        _cards = MapLayout.Cards(Document);
        _curves = MapLayout.Curves(OntologyMapEdits.Links(Document), _cards);
        _details = Document.Classes.Keys.ToDictionary(
            thing => thing,
            thing => Document.SlotNamesOf(thing)
                .Select(name => (name, slot: Document.SlotOf(thing, name)!))
                .Where(each => !Document.IsLink(each.slot))
                .Select(each => (each.name, ThingLook.IsConfidential(each.name, each.slot)))
                .ToList(),
            StringComparer.Ordinal);
        _preview = _question is null ? null : QuestionPreview.Of(Document, _question);
    }

    private IReadOnlyList<(string Name, bool Confidential)> DetailsOf(string thing) => _details.TryGetValue(thing, out var details) ? details : [];

    private IReadOnlyList<OntologyProblem> ProblemsOf(string thing) =>
        [.. Model.Problems.Where(problem => problem.Issue.Path is { } path
            && (path == $"classes.{thing}" || path.StartsWith($"classes.{thing}.", StringComparison.Ordinal)))];

    private OntologyChangeKind? ChangeOf(string thing)
    {
        if (Model.SavedDocument is not { } saved || Document is null)
        {
            return null;
        }

        return saved.Classes.Find(thing) is not { } before
            ? saved.Classes.Values.Any(other => SameHome(other, Document.Classes[thing])) ? OntologyChangeKind.Changed : OntologyChangeKind.Added
            : before.Equals(Document.Classes[thing]) && Document.SlotNamesOf(thing).All(name => Equals(saved.SlotOf(thing, name), Document.SlotOf(thing, name)))
                ? null
                : OntologyChangeKind.Changed;
    }

    private bool Lit(string thing) => _preview?.Things.Contains(thing) == true && !string.IsNullOrWhiteSpace(_question);

    private string CardClass(string name, OntologyClass thing) =>
        $"card{(thing.IsConfirmed ? string.Empty : " draft")}{(Lit(name) ? " lit" : string.Empty)}{(_peek?.Thing == name || _why == name ? " raised" : string.Empty)}"
        + (ChangeOf(name) is { } change ? $" {change.ToString().ToLowerInvariant()}" : string.Empty);

    private string CardLabel(string name, OntologyClass thing) =>
        $"{name}{(thing.IsConfirmed ? string.Empty : ", draft")}, from {ThingLook.SourceName(thing.Annotation(OntologyAnnotations.Source))}";

    private string LinkClass(MapLink link) =>
        $"link {(link.Confirmed ? "confirmed" : "suggested")}{(Lit(link.Thing) && Lit(link.Target) ? " lit" : string.Empty)}";

    private double? MatchOf(MapLink link) =>
        _report?.Links.FirstOrDefault(match => match.Thing == link.Thing && match.Link == link.Name) is { Checked: > 0 } measured ? measured.Ratio : link.Match;

    private string MatchTitle(MapLink link) => MatchOf(link) is { } match
        ? $"{Percent(match)} of {link.Thing} rows find their {link.Target}"
        : $"{LinkSentence(link)}: not measured yet. Check on data to see how well it lines up.";

    private async Task EditAsync(Func<OntologyDocument, OntologyDocument> edit, string what)
    {
        try
        {
            if (Model.Apply(edit, what))
            {
                await Changed.InvokeAsync();
            }
        }
        catch (ArgumentException exception)
        {
            _commandProblem = exception.Message;
        }
    }

    private async Task SetHelperAsync(string? helper)
    {
        Helper = helper;
        await HelperChanged.InvokeAsync(helper);
    }

    private Task Confirm(string thing) => EditAsync(document => OntologyMapEdits.Confirm(document, thing), $"Confirm {thing}");

    private Task AddFresh(string thing)
    {
        if (Model.Reset(OntologyScope.ForThing(thing)))
        {
            return Changed.InvokeAsync();
        }

        return Task.CompletedTask;
    }

    private Task RejectLink(MapLink link) => EditAsync(document => OntologyMapEdits.RejectLink(document, link.Name), $"Remove the link {LinkSentence(link)}");

    private void StartRename(string thing)
    {
        _renaming = thing;
        _renameText = thing;
    }

    private async Task RenameKey(KeyboardEventArgs args)
    {
        if (args.Key == "Enter")
        {
            await CommitRename();
        }
        else if (args.Key == "Escape")
        {
            _renaming = null;
        }
    }

    private async Task CommitRename()
    {
        if (_renaming is not { } from)
        {
            return;
        }

        _renaming = null;
        var to = _renameText.Trim();
        if (to.Length > 0 && to != from)
        {
            await EditAsync(document => OntologyMapEdits.Rename(document, from, to), $"Rename {from} to {to}");
        }
    }

    private void StartDescribe(string thing)
    {
        _describing = thing;
        _describeText = Document?.Classes.Find(thing)?.Description ?? string.Empty;
    }

    private async Task DescribeKey(KeyboardEventArgs args)
    {
        if (args.Key == "Enter")
        {
            await CommitDescribe();
        }
        else if (args.Key == "Escape")
        {
            _describing = null;
        }
    }

    private async Task CommitDescribe()
    {
        if (_describing is not { } thing)
        {
            return;
        }

        _describing = null;
        if (!string.Equals(_describeText.Trim(), Document?.Classes.Find(thing)?.Description ?? string.Empty, StringComparison.Ordinal))
        {
            await EditAsync(document => OntologyMapEdits.Describe(document, thing, _describeText), $"Describe {thing}");
        }
    }

    // Lowering a 🔒 asks why (spec §5.5b); the reason is written in neurail.sensitivity_override and audited on save.
    private void StartLower(string thing, string detail)
    {
        _lowering = (thing, detail);
        _lowerReason = string.Empty;
    }

    private async Task LowerKey(KeyboardEventArgs args)
    {
        if (args.Key == "Enter")
        {
            await LowerAsync();
        }
        else if (args.Key == "Escape")
        {
            _lowering = null;
        }
    }

    private async Task LowerAsync()
    {
        if (_lowering is not { } lowering || string.IsNullOrWhiteSpace(_lowerReason))
        {
            return;
        }

        _lowering = null;
        var reason = _lowerReason;
        await EditAsync(document => OntologyMapEdits.LowerSensitivity(document, lowering.Thing, lowering.Detail, reason), $"Lower {lowering.Thing}'s {lowering.Detail} to Internal");
    }

    private void ToggleWhy(string thing) => _why = _why == thing ? null : thing;

    private async Task PeekAsync(string thing)
    {
        if (_peek?.Thing == thing)
        {
            _peek = null;
            return;
        }

        _peek = new PeekState(thing);
        try
        {
            var peek = await Ontologies.PeekOntologyAsync(OntologyId, new OntologySampleDto(Model.Text, Model.Format, thing), CancellationToken.None);
            if (_peek?.Thing == thing)
            {
                _peek = _peek with { Rows = peek.Rows };
            }
        }
        catch (ApiException exception)
        {
            if (_peek?.Thing == thing)
            {
                _peek = _peek with { Error = Message(exception) };
            }
        }
    }

    private async Task CheckSamplesAsync()
    {
        _checking = true;
        try
        {
            _report = await Ontologies.CheckOntologySamplesAsync(OntologyId, new OntologySampleDto(Model.Text, Model.Format), CancellationToken.None);
            _commandProblem = null;
        }
        catch (ApiException exception)
        {
            _commandProblem = Message(exception);
        }
        finally
        {
            _checking = false;
        }
    }

    private static string Message(ApiException exception) =>
        exception.Errors.Count > 0 ? string.Join(" ", exception.Errors.SelectMany(problem => problem.Value)) : exception.Message;

    private sealed record PeekState(string Thing, IReadOnlyList<IReadOnlyList<OntologyPeekCell>>? Rows = null, string? Error = null);
}
