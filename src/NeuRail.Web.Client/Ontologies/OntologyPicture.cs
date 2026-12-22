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
    private OntologyLayout _known = OntologyLayout.Empty;
    private object? _problems;
    private OntologyDocument? _suggested;

    /// <summary>The document drawn: the last one that read; <see langword="null"/> before the first.</summary>
    public OntologyDocument? Document { get; private set; }

    /// <summary>What to draw; <see langword="null"/> before the first document that reads.</summary>
    public OntologyGraph? Graph { get; private set; }

    /// <summary>Every thing's place, for saving.</summary>
    public OntologyLayout Layout { get; private set; } = OntologyLayout.Empty;

    /// <summary>Whether the text doesn't read now, so the picture is of an earlier text.</summary>
    public bool IsStale { get; private set; }

    /// <summary>Starts from the saved picture of an ontology.</summary>
    /// <param name="saved">The saved picture.</param>
    public void Load(OntologyLayout saved)
    {
        ArgumentNullException.ThrowIfNull(saved);
        (_known, Document, Graph, Layout, _problems) = (saved, null, null, saved, null);
    }

    /// <summary>Follows the editor; cheap when nothing changed.</summary>
    /// <param name="model">The editor.</param>
    public void Update(OntologyEditorModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        IsStale = model.Document is null;
        if (model.Document is { } document && !(ReferenceEquals(document, Document) && ReferenceEquals(model.Problems, _problems) && ReferenceEquals(model.Suggested, _suggested)))
        {
            (Document, _problems, _suggested) = (document, model.Problems, model.Suggested);
            Draw(model.Problems);
        }
    }

    /// <summary>Puts a thing somewhere else.</summary>
    /// <param name="thing">The thing.</param>
    /// <param name="x">The centre, from the left.</param>
    /// <param name="y">The centre, from the top.</param>
    /// <returns>Whether it moved.</returns>
    public bool Move(string thing, double x, double y) => Move([thing], place => place with { X = x, Y = y });

    /// <summary>Moves the things of a source together.</summary>
    /// <param name="source">The source.</param>
    /// <param name="dx">How far to the right.</param>
    /// <param name="dy">How far down.</param>
    /// <returns>Whether anything moved.</returns>
    public bool MoveBox(string source, double dx, double dy) =>
        Move(Graph?.Boxes.FirstOrDefault(box => box.Source == source)?.Things ?? [], place => place with { X = place.X + dx, Y = place.Y + dy });

    private bool Move(IReadOnlyList<string> things, Func<ThingPlace, ThingPlace> move)
    {
        var moved = false;
        foreach (var thing in things)
        {
            if (Layout.Things.TryGetValue(thing, out var place))
            {
                var to = move(place);
                to = to with { X = Within(to.X), Y = Within(to.Y) };
                moved |= to != place;
                _known = _known.With(thing, to);
            }
        }

        if (moved)
        {
            Draw((IReadOnlyList<OntologyProblem>)_problems!);
        }

        return moved;
    }

    private static double Within(double at) => Math.Clamp(at, -OntologyLayout.MaxCoordinate, OntologyLayout.MaxCoordinate);

    private void Draw(IReadOnlyList<OntologyProblem> problems)
    {
        Layout = GraphLayout.Arrange(Document!, _known);
        _known = Layout.Things.Aggregate(_known, (so, pair) => so.Things.GetValueOrDefault(pair.Key) == pair.Value ? so : so.With(pair.Key, pair.Value));
        Graph = OntologyGraph.Build(Document!, _suggested, Layout, problems);
    }
}
