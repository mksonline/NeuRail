using NeuRail.Core.Ontology;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>
/// Try a question (spec §6): which things a question touches, which sources would be asked and which confirmed links
/// would join them, worked out in the browser without running anything. It matches words against names, aliases,
/// details and tables, the way the context pack (M11.2d) picks things.
/// </summary>
/// <param name="Things">The things the question touches.</param>
/// <param name="Sources">The sources they live in.</param>
/// <param name="Links">The confirmed links between them.</param>
/// <param name="Unconfirmed">Links between them that aren't confirmed, which Chat won't use.</param>
public sealed record QuestionPreview(IReadOnlyList<string> Things, IReadOnlyList<string> Sources, IReadOnlyList<MapLink> Links, IReadOnlyList<MapLink> Unconfirmed)
{
    /// <summary>
    /// Explain (spec §5.6, M11.2d): the reads Chat would run for these things, as <c>source: statement</c>; only
    /// confirmed things, only their confirmed details, with no value from the question in them.
    /// </summary>
    public IReadOnlyList<string> Queries { get; init; } = [];

    /// <summary>Works out what a question would touch.</summary>
    /// <param name="document">The ontology.</param>
    /// <param name="question">The question.</param>
    /// <returns>The preview.</returns>
    public static QuestionPreview Of(OntologyDocument document, string? question)
    {
        ArgumentNullException.ThrowIfNull(document);
        var words = (question ?? string.Empty).Split([' ', ',', '.', '?', '!', ';', ':', '\'', '"', '(', ')'], StringSplitOptions.RemoveEmptyEntries)
            .Where(word => word.Length > 2)
            .SelectMany(Forms)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var things = document.Classes
            .Where(pair => Names(document, pair.Key, pair.Value).Any(words.Contains))
            .Select(pair => pair.Key)
            .ToList();
        var sources = things.Select(thing => document.Classes[thing].Annotation(OntologyAnnotations.Source)).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var between = OntologyMapEdits.Links(document).Where(link => things.Contains(link.Thing) && things.Contains(link.Target)).ToList();
        // Chat joins only on links it may use: confirmed, between confirmed things (spec §5.2).
        var reads = NeuRail.Core.Ontology.OntologyContextPackBuilder.Reads(document, things, null, document.Name ?? "ontology", NeuRail.Core.Data.TableLimits.TextRows).Reads;
        return new QuestionPreview(
            things, sources, [.. between.Where(link => document.IsConfirmed(link.Thing, link.Name))], [.. between.Where(link => !document.IsConfirmed(link.Thing, link.Name))])
        {
            Queries = [.. reads.Select(read => $"{ThingLook.SourceName(read.Source)}: {read.Statement}")],
        };
    }

    private static IEnumerable<string> Names(OntologyDocument document, string name, OntologyClass thing) =>
        new[] { name, document.ValuesOf(name) is null ? thing.Annotation(OntologyAnnotations.Table)?.Split('.')[^1] : null }
            .Concat(thing.Aliases.SelectMany(alias => alias.Split(' ')))
            .Concat(document.SlotNamesOf(name).SelectMany(detail => detail.Split('_')))
            .OfType<string>()
            .Where(word => word.Length > 2 && !Common.Contains(word));

    // Detail words too common to say which thing a question means.
    private static readonly HashSet<string> Common = new(["name", "number", "date", "code", "type", "status", "created", "updated", "the", "and"], StringComparer.OrdinalIgnoreCase);

    private static IEnumerable<string> Forms(string word)
    {
        yield return word;
        if (word.EndsWith('s'))
        {
            yield return word[..^1];
        }
    }
}
