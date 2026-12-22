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
/// The Ontologies page's editor (the Advanced view's fallback, M11.2b): the text in YAML or JSON, checked with the
/// same Core validator the server runs (layers 1–3) on every change, the problems with their places, the switch
/// between YAML and JSON, discard, the comparison with the suggested baseline and reset at any scope, which one Undo
/// takes back. No UI here, so it is tested without a browser.
/// </summary>
public sealed class OntologyEditorModel
{
    private string? _undo;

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

    /// <summary>The document read from <see cref="Text"/>; <see langword="null"/> when it doesn't read.</summary>
    public OntologyDocument? Document { get; private set; }

    /// <summary>The problems, errors first.</summary>
    public IReadOnlyList<OntologyProblem> Problems { get; private set; } = [];

    /// <summary>Where each part of the document is written, from the last read.</summary>
    public OntologyPositions Positions { get; private set; } = OntologyPositions.None;

    /// <summary>Whether the text differs from the text saved.</summary>
    public bool IsDirty => !string.Equals(Text, SavedText, StringComparison.Ordinal) || Format != SavedFormat;

    /// <summary>Whether Undo can take back the last reset.</summary>
    public bool CanUndo => _undo is not null;

    /// <summary>What Undo takes back, such as "Undo reset" or "Undo: Rename CustMstr to Customer".</summary>
    public string UndoLabel { get; private set; } = "Undo";

    /// <summary>The document as last saved, or <see langword="null"/> when that text doesn't read.</summary>
    public OntologyDocument? SavedDocument => OntologySerializer.Read(SavedText, SavedFormat).Document;

    /// <summary>What the last reset changed, for the audit log; <see langword="null"/> when the edit isn't a reset.</summary>
    public string? LastReset { get; private set; }

    /// <summary>How many errors there are.</summary>
    public int Errors => Problems.Count(problem => problem.Issue.Severity == IssueSeverity.Error);

    /// <summary>Starts from an ontology as the server has it.</summary>
    /// <param name="ontology">The ontology.</param>
    public void Load(OntologyDto ontology)
    {
        ArgumentNullException.ThrowIfNull(ontology);
        SavedText = ontology.Document;
        SavedFormat = ontology.Format;
        Suggested = ontology.Suggested is null ? null : OntologySerializer.Read(ontology.Suggested, OntologyFormat.Yaml).Document;
        _undo = null;
        LastReset = null;
        Set(ontology.Document, ontology.Format);
    }

    /// <summary>Takes the text the user typed and checks it.</summary>
    /// <param name="text">The text.</param>
    public void Edit(string? text)
    {
        _undo = null;
        Set(text ?? string.Empty, Format);
    }

    /// <summary>Goes back to the text last saved.</summary>
    public void Discard()
    {
        _undo = null;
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

        var before = Text;
        Set(OntologySerializer.Write(OntologyDiff.Reset(Document, Suggested, scope, keepAddedLinks), Format), Format);
        _undo = before;
        LastReset = Describe(scope);
        UndoLabel = "Undo reset";
        return true;
    }

    /// <summary>
    /// Applies an edit the map made (Simple view) and writes the document back in the current format, so the text view
    /// shows it at once; Undo takes it back.
    /// </summary>
    /// <param name="edit">The edit.</param>
    /// <param name="what">What it does, for the Undo button.</param>
    /// <returns><see langword="false"/> when the text doesn't read, so the map can't edit it.</returns>
    public bool Apply(Func<OntologyDocument, OntologyDocument> edit, string what)
    {
        ArgumentNullException.ThrowIfNull(edit);
        if (Document is null)
        {
            return false;
        }

        var before = Text;
        Set(OntologySerializer.Write(edit(Document), Format), Format);
        _undo = before;
        LastReset = null;
        UndoLabel = $"Undo: {what}";
        return true;
    }

    /// <summary>Takes back the last reset.</summary>
    public void Undo()
    {
        if (_undo is { } before)
        {
            _undo = null;
            LastReset = null;
            Set(before, Format);
        }
    }

    /// <summary>Takes new suggestions from the server and keeps the text being edited.</summary>
    /// <param name="ontology">The ontology as the server has it now.</param>
    public void UseSuggested(OntologyDto ontology)
    {
        ArgumentNullException.ThrowIfNull(ontology);
        Suggested = ontology.Suggested is null ? null : OntologySerializer.Read(ontology.Suggested, OntologyFormat.Yaml).Document;
        Recheck();
    }

    /// <summary>Marks the text as saved, after the server took it.</summary>
    /// <param name="ontology">The ontology as saved.</param>
    public void Saved(OntologyDto ontology) => Load(ontology);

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

    private void Set(string text, OntologyFormat format)
    {
        Text = text;
        Format = format;
        var context = new OntologyValidationContext { Sources = Sources, Suggested = Suggested };
        var result = OntologyValidator.Default.Check(text, format, context);
        Document = result.Document;
        Positions = result.Positions;
        Problems = [.. result.Issues.Select(issue => new OntologyProblem(issue, result.Positions.Find(issue.Path)))];
    }

    /// <summary>Checks the text again, after <see cref="Sources"/> arrived.</summary>
    public void Recheck() => Set(Text, Format);
}
