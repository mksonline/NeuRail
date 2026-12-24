using NeuRail.Core.Ontology;
using NeuRail.Core.Validation;
using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>One problem in the text, where it is.</summary>
/// <param name="Issue">The problem.</param>
/// <param name="Span">Where it is; <see langword="null"/> when the path has no position.</param>
public sealed record OntologyProblem(ValidationIssue Issue, OntologySpan? Span);

/// <summary>A piece of one line of the editor's underline layer: plain text, or text with a problem under it.</summary>
/// <param name="Text">The text.</param>
/// <param name="Severity">The worst problem under it; <see langword="null"/> for plain text.</param>
public sealed record OntologyTextPiece(string Text, IssueSeverity? Severity);

/// <summary>The changes of one thing against the suggested baseline, for its card.</summary>
/// <param name="Thing">The thing's name, or <see langword="null"/> for changes outside any thing.</param>
/// <param name="Changes">Its changes.</param>
/// <param name="CanReset">Whether the thing can be reset to the suggestion.</param>
public sealed record OntologyThingChanges(string? Thing, IReadOnlyList<OntologyChange> Changes, bool CanReset);

/// <summary>
/// The Ontologies page's editor (M11.2b): the text in YAML or JSON, checked with the
/// same Core validator the server runs (layers 1–3) on every change, the problems with their places, the switch
/// between YAML and JSON, discard, the comparison with the suggested baseline and reset at any scope, the edits of the graph
/// and its panel, and the steps Undo and Redo walk (<c>.History.cs</c>). No UI here, so it is tested without a browser.
/// </summary>
public sealed partial class OntologyEditorModel
{
    private OntologyDocument? _savedDocument;

    /// <summary>The text being edited.</summary>
    public string Text { get; private set; } = string.Empty;

    /// <summary>The text as last saved.</summary>
    public string SavedText { get; private set; } = string.Empty;

    /// <summary>The text's format.</summary>
    public OntologyFormat Format { get; private set; } = OntologyFormat.Yaml;

    /// <summary>The format last saved.</summary>
    public OntologyFormat SavedFormat { get; private set; } = OntologyFormat.Yaml;

    /// <summary>The suggested baseline, or <see langword="null"/> before the first suggestion.</summary>
    public OntologyDocument? Suggested { get; private set; }

    /// <summary>The workspace's source names (database credentials and <c>$store:</c> names), for the source check.</summary>
    public IReadOnlySet<string>? Sources { get; set; }

    /// <summary>
    /// Whether this is what is known of a table or file rather than an ontology of the workspace: the panel then offers only
    /// what a source keeps (names, other names, descriptions, what is confirmed, and the tag).
    /// </summary>
    public bool IsSource { get; init; }

    /// <summary>The document read from <see cref="Text"/>; <see langword="null"/> when it doesn't read.</summary>
    public OntologyDocument? Document { get; private set; }

    /// <summary>
    /// What people said on the sources of its things, one thing per table or file; <see langword="null"/> when nobody said
    /// anything. It isn't part of the text.
    /// </summary>
    public OntologyDocument? Layers { get; private set; }

    /// <summary>
    /// The ontology as a run uses it (<see cref="OntologyLayers.Over"/>): <see cref="Document"/> with <see cref="Layers"/>
    /// where it is silent, and the same object without them. For showing only; every edit is one of <see cref="Document"/>.
    /// </summary>
    public OntologyDocument? Effective { get; private set; }

    /// <summary>The problems, errors first.</summary>
    public IReadOnlyList<OntologyProblem> Problems { get; private set; } = [];

    /// <summary>Where each part of the document is written, from the last read.</summary>
    public OntologyPositions Positions { get; private set; } = OntologyPositions.None;

    /// <summary>Whether the text differs from the text saved.</summary>
    public bool IsDirty => !string.Equals(Text, SavedText, StringComparison.Ordinal) || Format != SavedFormat;

    /// <summary>The document as last saved, or <see langword="null"/> when that text doesn't read.</summary>
    public OntologyDocument? SavedDocument => _savedDocument ??= OntologySerializer.Read(SavedText, SavedFormat).Document;

    /// <summary>What the last reset changed, for the audit log; <see langword="null"/> when the edit isn't a reset.</summary>
    public string? LastReset { get; private set; }

    /// <summary>How many errors there are.</summary>
    public int Errors => Problems.Count(problem => problem.Issue.Severity == IssueSeverity.Error);

    /// <summary>Starts from an ontology as the server has it.</summary>
    /// <param name="ontology">The ontology.</param>
    public void Load(OntologyDto ontology)
    {
        ArgumentNullException.ThrowIfNull(ontology);
        (SavedText, SavedFormat, _savedDocument) = (ontology.Document, ontology.Format, null);
        Take(ontology);
        Layout = OntologyLayout.Read(ontology.Layout);
        Forget();
        LastReset = null;
        Set(ontology.Document, ontology.Format);

        // The same text: reading a large ontology once more takes the browser most of a second.
        _savedDocument = Document;
    }

    /// <summary>Takes the text the user typed and checks it. What is typed until <see cref="EndTyping"/> is one step.</summary>
    /// <param name="text">The text.</param>
    public void Edit(string? text)
    {
        text ??= string.Empty;
        if (!_typing && !string.Equals(text, Text, StringComparison.Ordinal))
        {
            Remember(": typing");
            _typing = true;
        }

        Set(text, Format);
    }

    /// <summary>Goes back to the text last saved; Undo brings the changes back.</summary>
    public void Discard()
    {
        if (!string.Equals(Text, SavedText, StringComparison.Ordinal))
        {
            Remember(": discard changes");
        }

        LastReset = null;
        Set(SavedText, SavedFormat);
    }

    /// <summary>Writes the document in the other format; only when it reads, so nothing is lost.</summary>
    /// <param name="format">The format to show.</param>
    /// <returns><see langword="false"/> when the text doesn't read and stays as it is.</returns>
    public bool SwitchTo(OntologyFormat format)
    {
        if (format == Format)
        {
            return true;
        }

        if (Document is null)
        {
            return false;
        }

        EndTyping();
        Set(OntologySerializer.Write(Document, format), format);
        return true;
    }

    /// <summary>The changes against the suggested baseline, one card per thing in the document's order.</summary>
    /// <returns>The cards; empty without a baseline or when the text doesn't read.</returns>
    public IReadOnlyList<OntologyThingChanges> Changes()
    {
        if (Suggested is null || Document is null)
        {
            return [];
        }

        var suggested = Suggested;
        var document = Document;
        return [.. OntologyDiff.Compare(document, suggested)
            .GroupBy(change => change.Scope.Kind == OntologyScopeKind.Thing ? change.Scope.Name : change.Scope.Thing)
            .Select(group => new OntologyThingChanges(
                group.Key,
                [.. group],
                group.Key is not null && OntologyDiff.CanReset(document, suggested, OntologyScope.ForThing(group.Key))))];
    }

    /// <summary>Resets part of the document to the suggested baseline; Undo takes it back.</summary>
    /// <param name="scope">What to reset.</param>
    /// <param name="keepAddedLinks">For the whole document: keep the links the user added.</param>
    /// <returns><see langword="false"/> when there is nothing to reset to or the text doesn't read.</returns>
    public bool Reset(OntologyScope scope, bool keepAddedLinks = true)
    {
        ArgumentNullException.ThrowIfNull(scope);
        if (Suggested is null || Document is null || !OntologyDiff.CanReset(Document, Suggested, scope))
        {
            return false;
        }

        var reset = OntologyDiff.Reset(Document, Suggested, scope, keepAddedLinks && !IsSource);
        reset = IsSource ? OneDetailAColumn(reset, Document) : reset;
        Remember(" reset");
        Set(OntologySerializer.Write(reset, Format), Format);
        LastReset = Describe(scope);
        return true;
    }

    // On a source each column has one detail: the one a reset brings back takes the place of the one that was renamed.
    private static OntologyDocument OneDetailAColumn(OntologyDocument reset, OntologyDocument before)
    {
        string? ColumnOf(string thing, string slot) => reset.SlotOf(thing, slot) is { } found ? OntologyNames.ColumnOf(slot, found) : null;
        var result = reset;
        foreach (var (name, thing) in reset.Classes)
        {
            var had = before.Classes.Find(name)?.Slots ?? [];
            var back = thing.Slots.Where(slot => !had.Contains(slot, StringComparer.Ordinal)).Select(slot => ColumnOf(name, slot)).ToHashSet(StringComparer.Ordinal);
            var old = thing.Slots.Where(slot => had.Contains(slot, StringComparer.Ordinal) && back.Contains(ColumnOf(name, slot))).ToList();
            result = old.Count == 0 ? result : result with
            {
                Classes = result.Classes.SetItem(name, thing with { Slots = [.. thing.Slots.Except(old, StringComparer.Ordinal)], SlotUsage = old.Aggregate(thing.SlotUsage, (usage, slot) => usage.Remove(slot)) }),
            };
        }

        var used = result.Classes.Values.SelectMany(thing => thing.Slots).ToHashSet(StringComparer.Ordinal);
        return result with { Slots = result.Slots.Keys.Where(slot => !used.Contains(slot)).ToList().Aggregate(result.Slots, (slots, slot) => slots.Remove(slot)) };
    }

    /// <summary>
    /// Applies an edit the graph or its panel made and writes the document back in the current format, so the text shows it
    /// at once; Undo takes it back. A thing that got another name keeps its place in the picture.
    /// </summary>
    /// <param name="edit">The edit.</param>
    /// <param name="what">What it does, for the Undo button.</param>
    /// <param name="place">What the same step does to the picture, such as where a new thing goes; <see langword="null"/> for nothing.</param>
    /// <returns><see langword="false"/> when the text doesn't read, so it can't be edited this way, or the edit changed nothing.</returns>
    public bool Apply(Func<OntologyDocument, OntologyDocument> edit, string what, Func<OntologyLayout, OntologyLayout>? place = null)
    {
        ArgumentNullException.ThrowIfNull(edit);
        if (Document is not { } before)
        {
            return false;
        }

        var after = edit(before);
        if (ReferenceEquals(after, before))
        {
            return false;
        }

        Remember($": {what}");
        LastReset = null;
        Set(OntologySerializer.Write(after, Format), Format);
        Layout = Renamed(before, after) is var (from, to) ? Layout.Renamed(from, to) : Layout;
        Layout = place?.Invoke(Layout) ?? Layout;
        return true;
    }

    /// <summary>Whether a reset of a part to NeuRail's guess would change anything.</summary>
    /// <param name="scope">The part.</param>
    /// <returns><see langword="false"/> for a part that is as guessed, or that was added by hand.</returns>
    public bool Differs(OntologyScope scope) =>
        Suggested is { } suggested && Document is { } document && OntologyDiff.CanReset(document, suggested, scope) && !OntologyDiff.Reset(document, suggested, scope, keepAddedLinks: false).Equals(document);

    /// <summary>Takes new suggestions from the server and keeps the text being edited.</summary>
    /// <param name="ontology">The ontology as the server has it now.</param>
    public void UseSuggested(OntologyDto ontology)
    {
        ArgumentNullException.ThrowIfNull(ontology);
        Take(ontology);
        Recheck();
    }

    /// <summary>Marks the text as saved, after the server took it. What was done before can still be undone.</summary>
    /// <param name="ontology">The ontology as saved.</param>
    public void Saved(OntologyDto ontology)
    {
        ArgumentNullException.ThrowIfNull(ontology);
        EndTyping();
        (SavedText, SavedFormat, _savedDocument) = (ontology.Document, ontology.Format, null);
        Take(ontology);
        LastReset = null;
        Set(ontology.Document, ontology.Format);
    }

    /// <summary>The pieces of each line for the underline layer: the text with each problem's place marked.</summary>
    /// <returns>One list of pieces per line of <see cref="Text"/>.</returns>
    public IReadOnlyList<IReadOnlyList<OntologyTextPiece>> Lines()
    {
        var lines = Text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var marks = new IssueSeverity?[lines.Length][];
        for (var i = 0; i < lines.Length; i++)
        {
            marks[i] = new IssueSeverity?[lines[i].Length + 1];
        }

        foreach (var problem in Problems.Where(problem => problem.Span is not null).Reverse())
        {
            var span = problem.Span!.Value;
            for (var line = Math.Max(span.Line, 1); line <= Math.Min(Math.Max(span.EndLine, span.Line), lines.Length); line++)
            {
                var row = marks[line - 1];
                var from = line == span.Line ? Math.Clamp(span.Column - 1, 0, row.Length - 1) : 0;
                var to = line == span.EndLine && span.EndColumn > span.Column ? Math.Clamp(span.EndColumn - 1, from + 1, row.Length) : line == span.EndLine || span.EndLine < span.Line ? from + 1 : row.Length;
                for (var c = from; c < to; c++)
                {
                    row[c] = Worse(row[c], problem.Issue.Severity);
                }
            }
        }

        var result = new List<IReadOnlyList<OntologyTextPiece>>(lines.Length);
        for (var i = 0; i < lines.Length; i++)
        {
            // A mark past the line's end shows on a space, so a problem at the end of a line is still seen.
            var text = lines[i] + (marks[i][^1] is null ? string.Empty : " ");
            var pieces = new List<OntologyTextPiece>();
            var start = 0;
            for (var c = 1; c <= text.Length; c++)
            {
                if (c == text.Length || marks[i][c] != marks[i][start])
                {
                    pieces.Add(new OntologyTextPiece(text[start..c], marks[i][start]));
                    start = c;
                }
            }

            result.Add(pieces);
        }

        return result;
    }

    private static IssueSeverity? Worse(IssueSeverity? a, IssueSeverity b) => a is null || b > a ? b : a;

    private static string Describe(OntologyScope scope) => scope.Kind switch
    {
        OntologyScopeKind.Whole => "the whole ontology",
        OntologyScopeKind.Thing => $"thing {scope.Name}",
        OntologyScopeKind.Detail => $"detail {scope.Thing}.{scope.Name}",
        OntologyScopeKind.Link => $"link {scope.Name}",
        _ => $"source {scope.Name}",
    };

    // What the server says beside the document: NeuRail's guess, and what people said on the sources.
    private void Take(OntologyDto ontology)
    {
        Suggested = ontology.Suggested is null ? null : OntologySerializer.Read(ontology.Suggested, OntologyFormat.Yaml).Document;
        Layers = ontology.Layers is null ? null : OntologySerializer.Read(ontology.Layers, OntologyFormat.Yaml).Document;
    }

    private void Set(string text, OntologyFormat format)
    {
        Text = text;
        Format = format;
        var context = new OntologyValidationContext { Sources = Sources, Suggested = Suggested };
        var result = OntologyValidator.Default.Check(text, format, context);
        Document = result.Document;
        Effective = Document is { } document && Layers is { } layers ? OntologyLayers.Over(document, layers) : Document;
        Positions = result.Positions;

        // On a source, a tag someone lowered with a reason is settled: it isn't said again each time.
        Problems = [.. result.Issues.Where(issue => !IsSource || issue.Code != IssueCodes.SensitivityLowered).Select(issue => new OntologyProblem(issue, result.Positions.Find(issue.Path)))];
    }

    /// <summary>Checks the text again, after <see cref="Sources"/> arrived.</summary>
    public void Recheck() => Set(Text, Format);
}
