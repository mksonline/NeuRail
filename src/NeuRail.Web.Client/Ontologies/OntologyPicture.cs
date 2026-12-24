using NeuRail.Core.Ontology;
using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>
/// The graph of the ontology being edited: where things are, and what to draw. It follows the editor's text and keeps the
/// last picture while the text doesn't read, so a half-typed line doesn't clear the screen. A circle moves only when someone
/// moves it; a thing that goes and comes back (cut and paste, undo) finds its place again.
/// </summary>
public sealed class OntologyPicture
{
    /// <summary>With more things than this, the small map shows, and large boxes open closed.</summary>
    internal const int ManyThings = 40;

    /// <summary>A box with more things than this is a large one.</summary>
    internal const int LargeBox = 12;

    // Every place anything has had, so a thing that is cut and pasted in the text comes back where it was.
    private OntologyLayout _known = OntologyLayout.Empty;
    private object? _problems;
    private object? _saved;
    private OntologyDocument? _layers;
    private OntologyDocument? _suggested;
    private OntologySampleReport? _report;
    private IReadOnlyList<OntologyProposal> _proposals = [];

    /// <summary>The document drawn: the last one that read; <see langword="null"/> before the first.</summary>
    public OntologyDocument? Document { get; private set; }

    /// <summary>What to draw; <see langword="null"/> before the first document that reads.</summary>
    public OntologyGraph? Graph { get; private set; }

    /// <summary>Every thing's place, for saving; the editor holds the same one (<see cref="OntologyEditorModel.Layout"/>).</summary>
    public OntologyLayout Layout { get; private set; } = OntologyLayout.Empty;

    /// <summary>Whether the text doesn't read now, so the picture is of an earlier text.</summary>
    public bool IsStale { get; private set; }

    /// <summary>Follows the editor, and gives it the places of things nobody has placed; cheap when nothing changed.</summary>
    /// <param name="model">The editor.</param>
    /// <param name="report">What the last Check on data found; <see langword="null"/> before the first.</param>
    /// <param name="proposals">What someone typed and hasn't answered yet.</param>
    public void Update(OntologyEditorModel model, OntologySampleReport? report = null, IReadOnlyList<OntologyProposal>? proposals = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        proposals ??= [];
        IsStale = model.Document is null;
        if (model.Document is not { } document || (ReferenceEquals(document, Document) && ReferenceEquals(model.Problems, _problems) && ReferenceEquals(model.Layers, _layers) && ReferenceEquals(model.Suggested, _suggested)
            && ReferenceEquals(model.Layout, Layout) && ReferenceEquals(model.SavedDocument, _saved) && ReferenceEquals(report, _report)
            && proposals.SequenceEqual(_proposals)))
        {
            return;
        }

        if (!ReferenceEquals(model.Layout, Layout))
        {
            _known = model.Layout.Things.Aggregate(new OntologyLayout { Things = _known.Things, Collapsed = model.Layout.Collapsed, Dismissed = model.Layout.Dismissed }, (so, pair) => so.With(pair.Key, pair.Value));
        }

        (Document, _problems, _layers, _suggested, _saved, _report, _proposals) = (document, model.Problems, model.Layers, model.Suggested, model.SavedDocument, report, [.. proposals]);
        var isNew = !document.Classes.Keys.Any(_known.Things.ContainsKey);
        Layout = GraphLayout.Arrange(document, _known);
        if (isNew && document.Classes.Count > ManyThings)
        {
            // A large ontology nobody has arranged opens with its large boxes closed.
            Layout = document.Classes.Values.Select(thing => thing.Annotation(OntologyAnnotations.Source)).OfType<string>().Where(source => !string.IsNullOrWhiteSpace(source))
                .CountBy(source => source, StringComparer.OrdinalIgnoreCase).Where(box => box.Value > LargeBox).Aggregate(Layout, (so, box) => so.Collapse(box.Key, true));
            _known = new OntologyLayout { Things = _known.Things, Collapsed = Layout.Collapsed, Dismissed = Layout.Dismissed };
        }

        _known = Layout.Things.Aggregate(_known, (so, pair) => so.Things.GetValueOrDefault(pair.Key) == pair.Value ? so : so.With(pair.Key, pair.Value));

        // A thing found under another name took its place along; the old name would say it twice.
        var moved = _known.Things.Where(pair => pair.Value.Of is not null && !document.Classes.ContainsKey(pair.Key) && Layout.Things.ContainsValue(pair.Value)).Select(pair => pair.Key).ToList();
        _known = moved.Count == 0 ? _known : new OntologyLayout { Things = _known.Things.RemoveRange(moved), Collapsed = _known.Collapsed, Dismissed = _known.Dismissed };
        model.Settle(Layout);
        Graph = OntologyGraph.Build(document, _suggested, Layout, model.Problems, model.SavedDocument, report, _proposals, model.Effective);
    }

    /// <summary>The picture with a thing somewhere else.</summary>
    /// <param name="thing">The thing.</param>
    /// <param name="x">The centre, from the left.</param>
    /// <param name="y">The centre, from the top.</param>
    /// <returns>The new picture; the same one when nothing moved.</returns>
    public OntologyLayout Moved(string thing, double x, double y) => Moved([thing], place => place with { X = x, Y = y });

    /// <summary>The picture with the things of a source moved together.</summary>
    /// <param name="source">The source.</param>
    /// <param name="dx">How far to the right.</param>
    /// <param name="dy">How far down.</param>
    /// <returns>The new picture; the same one when nothing moved.</returns>
    public OntologyLayout BoxMoved(string source, double dx, double dy) =>
        Moved(Graph?.Boxes.FirstOrDefault(box => string.Equals(box.Source, source, StringComparison.OrdinalIgnoreCase))?.Things ?? [], place => place with { X = place.X + dx, Y = place.Y + dy });

    /// <summary>The picture laid out afresh, as if nobody had moved anything; the colours stay.</summary>
    /// <returns>The new picture.</returns>
    public OntologyLayout Tidied()
    {
        if (Document is null)
        {
            return Layout;
        }

        var fresh = GraphLayout.Arrange(Document, new OntologyLayout { Collapsed = Layout.Collapsed, Dismissed = Layout.Dismissed });
        return fresh.Things.Aggregate(fresh, (so, pair) => so.With(pair.Key, pair.Value with { Colour = Layout.Things.GetValueOrDefault(pair.Key)?.Colour ?? pair.Value.Colour }));
    }

    /// <summary>The picture to keep on the server: also the places of things the saved ontology still has under a name that isn't on the map now.</summary>
    /// <returns>The picture.</returns>
    public OntologyLayout Kept() => ((OntologyDocument?)_saved)?.Classes.Keys.Where(thing => !Layout.Things.ContainsKey(thing) && _known.Things.ContainsKey(thing))
        .Take(Math.Max(0, OntologyLayout.MaxEntries - Layout.Things.Count)).Aggregate(Layout, (so, thing) => so.With(thing, _known.Things[thing])) ?? Layout;

    private OntologyLayout Moved(IReadOnlyList<string> things, Func<ThingPlace, ThingPlace> move)
    {
        var layout = Layout;
        foreach (var thing in things)
        {
            if (Layout.Things.TryGetValue(thing, out var place))
            {
                var to = move(place);
                to = to with { X = Within(to.X), Y = Within(to.Y) };
                layout = to == place ? layout : layout.With(thing, to);
            }
        }

        return layout;
    }

    private static double Within(double at) => Math.Clamp(at, -OntologyLayout.MaxCoordinate, OntologyLayout.MaxCoordinate);
}
