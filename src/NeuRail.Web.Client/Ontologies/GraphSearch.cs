using NeuRail.Core.Ontology;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>A place in the ontology a search found.</summary>
/// <param name="Selection">The thing or link to select; a detail's hit selects its thing.</param>
/// <param name="Title">What it is: "Employee", "Employee · first_name" or "Employee · manager".</param>
/// <param name="Matched">The words that matched, such as an alias or a column.</param>
public sealed record GraphHit(OntologySelection Selection, string Title, string Matched);

/// <summary>Finds things, details and links by name, other name, column or wording, by the start of a word (spec §6.7).</summary>
public static class GraphSearch
{
    /// <summary>The most places a search gives.</summary>
    public const int MaxHits = 12;

    /// <summary>Finds places in a document; a thing's own name first, then its other names, then details and links.</summary>
    /// <param name="document">The document.</param>
    /// <param name="text">What the user typed: each word must start a word of the name.</param>
    /// <returns>At most <see cref="MaxHits"/> places.</returns>
    public static IReadOnlyList<GraphHit> Find(OntologyDocument document, string? text)
    {
        ArgumentNullException.ThrowIfNull(document);
        var typed = Words(text ?? string.Empty);
        if (typed.Count == 0)
        {
            return [];
        }

        string? Match(IEnumerable<string?> names) =>
            names.FirstOrDefault(name => name is not null && Words(name) is var words && typed.TrueForAll(part => words.Exists(word => word.StartsWith(part, StringComparison.OrdinalIgnoreCase))));

        var things = document.Classes.Select(pair => (pair.Key, named: Match([pair.Key]), also: Match(pair.Value.Aliases))).ToList();
        var details = document.Classes.Keys.SelectMany(thing => document.SlotNamesOf(thing)
            .Select(name => (thing, name, slot: document.SlotOf(thing, name)))
            .Where(each => each.slot is not null)
            .Select(each => (each.thing, each.name, link: document.IsLink(each.slot!), matched: Match([each.name, each.slot!.Title, .. each.slot.Aliases, each.slot.Annotation(OntologyAnnotations.Column)])))
            .Where(each => each.matched is not null)
            .Select(each => new GraphHit(each.link ? OntologySelection.OfLink(each.thing, each.name) : OntologySelection.OfThing(each.thing), $"{each.thing} · {each.name}", each.matched!)));
        return
        [
            .. things.Where(each => each.named is not null).Select(each => new GraphHit(OntologySelection.OfThing(each.Key), each.Key, each.named!))
                .Concat(things.Where(each => each.named is null && each.also is not null).Select(each => new GraphHit(OntologySelection.OfThing(each.Key), each.Key, each.also!)))
                .Concat(details)
                .Take(MaxHits),
        ];
    }

    // first_name, firstName and "first name" are all the words first and name.
    private static List<string> Words(string text)
    {
        var words = new List<string>();
        var start = -1;
        for (var i = 0; i <= text.Length; i++)
        {
            var inside = i < text.Length && char.IsLetterOrDigit(text[i]);
            if (start >= 0 && (!inside || (char.IsUpper(text[i]) && char.IsLower(text[i - 1]))))
            {
                words.Add(text[start..i]);
                start = -1;
            }

            if (inside && start < 0)
            {
                start = i;
            }
        }

        return words;
    }
}
