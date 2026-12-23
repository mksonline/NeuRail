using NeuRail.Core.Ontology;
using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Client.Ontologies;

/// <content>What is drawn beside the document's own circles and arrows: collapsed boxes and what is proposed.</content>
public sealed partial class OntologyGraph
{
    // The collapsed boxes: a tile where the box's middle is, and one arrow per pair of ends with how many it stands for.
    private OntologyGraph Gathered(OntologyLayout layout)
    {
        var closed = Boxes.Where(box => layout.Collapsed.Contains(box.Source)).ToList();
        if (closed.Count == 0)
        {
            return this;
        }

        var inside = closed.SelectMany(box => box.Things.Select(thing => (thing, key: GraphTile.KeyOf(box.Source)))).ToDictionary(each => each.thing, each => each.key, StringComparer.Ordinal);
        var places = Nodes.ToDictionary(node => node.Thing, StringComparer.Ordinal);
        string End(string thing) => inside.GetValueOrDefault(thing, thing);
        return new OntologyGraph(Nodes, Edges, Boxes, _problems)
        {
            Removed = Removed,
            Inside = inside,
            Tiles =
            [
                .. closed.Select(box => new GraphTile(
                    box.Source, box.Label, box.Things.Count,
                    (box.Things.Min(thing => places[thing].X) + box.Things.Max(thing => places[thing].X)) / 2,
                    (box.Things.Min(thing => places[thing].Y) + box.Things.Max(thing => places[thing].Y)) / 2)),
            ],
            Bundles =
            [
                .. Edges.Where(edge => (inside.ContainsKey(edge.Thing) || inside.ContainsKey(edge.Target)) && End(edge.Thing) != End(edge.Target))
                    .GroupBy(edge => (From: End(edge.Thing), To: End(edge.Target)))
                    .Select(group => new GraphBundle(group.Key.From, group.Key.To, group.Count(), group.Any(edge => edge.State == GraphState.Confirmed) ? GraphState.Confirmed : GraphState.Draft)),
            ],
        };
    }

    // What is proposed, each in a free place or lane. What a collapsed box holds is proposed in the panel only.
    private OntologyGraph Guessing(OntologyDocument document, IReadOnlyList<OntologySuggestion> suggestions, IReadOnlyList<OntologyProposal> proposals)
    {
        if (suggestions.Count == 0 && proposals.Count == 0)
        {
            return this;
        }

        var nodes = Nodes.ToDictionary(node => node.Thing, StringComparer.Ordinal);
        var taken = Nodes.Select(node => (node.X, node.Y)).ToList();
        var lanes = Edges.CountBy(Ends).ToDictionary();
        var guesses = new List<GraphGuess>();
        GraphEdge Arrow(string key, string thing, string target, string sentence)
        {
            var edge = new GraphEdge(GraphEdgeKind.Link, thing, key, target, string.Empty, null, sentence, GraphState.Suggested, 0, 1, 0);
            var lane = lanes.GetValueOrDefault(Ends(edge));
            lanes[Ends(edge)] = lane + 1;
            return edge with { Lane = lane, Lanes = lane + 1 };
        }

        void Circle(string key, string parent, string name, string sentence)
        {
            var (x, y) = GraphLayout.Free((nodes[parent].X, nodes[parent].Y), taken);
            taken.Add((x, y));
            guesses.Add(new GraphGuess(key, parent, $"{name}?", sentence, x, y, $"?{key}", Arrow(key, parent, $"?{key}", sentence)));
        }

        foreach (var each in suggestions.Where(each => Shows(each.Thing) && nodes.ContainsKey(each.Thing) && (each.Target is null || (Shows(each.Target) && nodes.ContainsKey(each.Target)))))
        {
            var sentence = OntologySuggestions.Sentence(each, document);
            switch (each.Kind)
            {
                case OntologySuggestionKind.Identifier:
                    guesses.Add(new GraphGuess(each.Key, each.Thing, $"ID? {each.Detail}", sentence, nodes[each.Thing].X, nodes[each.Thing].Y + nodes[each.Thing].Radius + 16, null, null));
                    break;
                case OntologySuggestionKind.ThingFromColumn:
                    Circle(each.Key, each.Thing, each.Detail, sentence);
                    break;
                default:
                    guesses.Add(new GraphGuess(each.Key, each.Thing, $"{each.Detail}?", sentence, 0, 0, null, Arrow(each.Key, each.Thing, each.Target!, sentence)));
                    break;
            }
        }

        foreach (var proposal in proposals)
        {
            var key = $"tell:{proposal.Id}";
            foreach (var (thing, target, made, wording) in Drawn(document, proposal).Take(1))
            {
                if (!Shows(thing) || !nodes.ContainsKey(thing) || (!made && (!Shows(target) || !nodes.ContainsKey(target))))
                {
                    continue;
                }

                if (made)
                {
                    Circle(key, thing, target, proposal.Text);
                }
                else
                {
                    guesses.Add(new GraphGuess(key, thing, $"{wording}?", proposal.Text, 0, 0, null, Arrow(key, thing, target, proposal.Text)));
                }
            }
        }

        return new OntologyGraph(Nodes, Edges, Boxes, _problems) { Removed = Removed, Tiles = Tiles, Bundles = Bundles, Inside = Inside, Guesses = guesses };
    }

    // The new arrow a typed sentence makes, and whether its end is a new thing. Every other change shows in the list only.
    private static IEnumerable<(string Thing, string Target, bool Made, string Wording)> Drawn(OntologyDocument document, OntologyProposal proposal)
    {
        OntologyDocument after;
        try
        {
            after = proposal.Apply(document);
        }
        catch (ArgumentException)
        {
            // The map changed since it was typed; Apply says why it can't be done.
            return [];
        }

        if (document.Classes.Keys.Any(thing => !after.Classes.ContainsKey(thing)))
        {
            return [];
        }

        var known = OntologyMapEdits.Links(document).Select(link => (link.Thing, link.Name, link.Target)).ToHashSet();
        return OntologyMapEdits.Links(after).Where(link => !known.Contains((link.Thing, link.Name, link.Target)))
            .Select(link => (link.Thing, link.Target, !document.Classes.ContainsKey(link.Target), link.Title ?? PlainWording(after, link.Thing, link.Target)));
    }
}
