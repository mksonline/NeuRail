using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using static NeuRail.Infrastructure.Ontologies.OntologySampleChecker;

namespace NeuRail.Infrastructure.Ontologies;

/// <summary>
/// Finds what the values of a sample show and the ontology doesn't say (spec §5.7): which detail tells the rows of a thing
/// apart, which column hides a thing of its own, and which values are another row's ID. Pure: it gets the rows the check
/// read. It returns names and counts only, and never looks at a Confidential detail or at one whose values look personal.
/// </summary>
internal static class OntologySuggestionFinder
{
    /// <summary>The most suggestions of one check.</summary>
    internal const int MaxSuggestions = 20;

    /// <summary>The most of them that are links: matching numbers happen by chance.</summary>
    internal const int MaxLinks = 5;

    private const int MinValues = 3;
    private const int MaxValues = 50;
    private const double MaxShare = 0.2;
    private const double MinMatch = 0.95;
    private const int MinTargets = 3;

    // Whole numbers up to this, under a name that doesn't look like a key, are taken for an amount, a rating or an age.
    private const decimal MaxCounting = 100;

    // The values compared with IDs in one check: with hundreds of things on one table, every number is an ID of all of them.
    internal const int MaxComparisons = 20_000_000;

    // A longer text is a sentence, not a key; comparing long texts with hundreds of things would take a check minutes.
    private const int MaxKeyLength = 100;

    private static readonly string[] KeyEndings = ["id", "no", "number", "code", "key"];
    private static readonly string[] OwnerWords = ["mgr", "manager", "parent", "owner"];

    /// <summary>Finds the suggestions.</summary>
    /// <param name="document">The ontology.</param>
    /// <param name="rowsByThing">The rows read for each thing whose table could be read.</param>
    /// <param name="personal">Which columns' values look personal, as far as the check has looked.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <param name="maxComparisons">How many values may be compared with IDs before the rest is left alone.</param>
    /// <returns>The suggestions, best first, and the things with too few rows to suggest anything.</returns>
    public static (IReadOnlyList<OntologySuggestion> Suggestions, IReadOnlyList<string> TooFewRows) Find(
        OntologyDocument document, IReadOnlyDictionary<string, Table> rowsByThing, PersonalValues personal, CancellationToken cancellationToken = default, int maxComparisons = MaxComparisons)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(rowsByThing);
        ArgumentNullException.ThrowIfNull(personal);
        var facts = new Dictionary<(Table Table, int Column), Facts>();
        var labels = new OntologyColumnLabels(document);
        var candidates = new List<Candidate>();
        var tooFew = new List<string>();
        foreach (var (thing, table) in rowsByThing.Where(pair => document.ValuesOf(pair.Key) is null))
        {
            if (table.Rows.Count < IOntologySampleChecker.MinRowsToSuggest)
            {
                tooFew.Add(thing);
                continue;
            }

            foreach (var detail in document.SlotNamesOf(thing))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var slot = document.SlotOf(thing, detail)!;
                var column = table.IndexOf(OntologyNames.ColumnOf(detail, slot));
                if (column < 0 || document.IsLink(slot) || !MayShow(labels, personal, HomeOf(document, thing), detail, slot, table, column))
                {
                    continue;
                }

                if (!facts.TryGetValue((table, column), out var known))
                {
                    facts[(table, column)] = known = Facts.Of(table, column);
                }

                candidates.Add(new Candidate(thing, detail, slot, table, column, known));
            }
        }

        var identifiers = Identifiers(document, candidates);
        var links = Links(document, rowsByThing, candidates, identifiers, facts, labels, personal, maxComparisons, cancellationToken);
        var linked = links.Select(link => (link.Thing, link.Detail)).ToHashSet();
        var things = Things(document, candidates.Where(each => !linked.Contains((each.Thing, each.Detail)) && !IsIdentifier(identifiers, each)));
        return ([.. identifiers.Values.Select(each => each.Suggestion).Concat(links.Take(MaxLinks)).Concat(things).Take(MaxSuggestions)], tooFew);
    }

    // The ID (rule 1): one per thing that has none. A name that looks like a key first, then a whole number, then the
    // document's order. A price or a moment can differ on every row without saying which row it is.
    private static Dictionary<string, (Candidate Detail, OntologySuggestion Suggestion)> Identifiers(OntologyDocument document, IEnumerable<Candidate> candidates) =>
        candidates.GroupBy(each => each.Thing, StringComparer.Ordinal)
            .Where(group => document.IdentifierOf(group.Key) is null)
            .Select(group => group
                .Where(each => each.Facts.Values.Count == each.Table.Rows.Count && each.Facts.Distinct == each.Facts.Values.Count && (each.Facts.IsWhole || each.Facts.IsText))
                .OrderByDescending(each => LooksLikeKey(each.Detail)).ThenByDescending(each => each.Facts.IsWhole)
                .FirstOrDefault())
            .OfType<Candidate>()
            .ToDictionary(
                each => each.Thing,
                each => (each, new OntologySuggestion(OntologySuggestionKind.Identifier, each.Thing, each.Detail, null, each.Facts.Values.Count, each.Facts.Distinct, 0)),
                StringComparer.Ordinal);

    // A thing hidden in a column (rule 2): a few texts that repeat, with no list of allowed values that says so already.
    private static IEnumerable<OntologySuggestion> Things(OntologyDocument document, IEnumerable<Candidate> candidates)
    {
        var made = document.Classes.Keys.Select(document.HomeOf).OfType<OntologyHome>().Where(home => home.Column is not null).ToHashSet();
        return candidates
            .Where(each => each.Facts.IsText && each.Slot.Identifier != true && !(each.Slot.Range is { } range && document.Enums.ContainsKey(range))
                && each.Facts.Distinct is >= MinValues and <= MaxValues && each.Facts.Distinct <= each.Table.Rows.Count * MaxShare
                && document.HomeOf(each.Thing) is { } home && !made.Contains(home with { Column = each.Table.Columns[each.Column].Name }))
            .DistinctBy(each => (each.Table, each.Column))
            .OrderBy(each => each.Facts.Distinct)
            .Select(each => new OntologySuggestion(OntologySuggestionKind.ThingFromColumn, each.Thing, each.Detail, null, each.Facts.Values.Count, each.Facts.Distinct, 0));
    }

    // Links (rule 3): nearly all of a detail's values are an ID of one thing, the same or another, and reach several of its rows.
    private static List<OntologySuggestion> Links(
        OntologyDocument document,
        IReadOnlyDictionary<string, Table> rowsByThing,
        List<Candidate> candidates,
        Dictionary<string, (Candidate Detail, OntologySuggestion Suggestion)> identifiers,
        Dictionary<(Table Table, int Column), Facts> facts,
        OntologyColumnLabels labels,
        PersonalValues personal,
        int maxComparisons,
        CancellationToken cancellationToken)
    {
        var targets = new List<Target>();
        foreach (var (thing, table) in rowsByThing)
        {
            if (identifiers.TryGetValue(thing, out var suggested))
            {
                targets.Add(new Target(thing, suggested.Detail.Table, suggested.Detail.Column, suggested.Detail.Facts, suggested.Detail.Detail));
            }
            else if (document.IdentifierOf(thing) is { } identifier
                && document.SlotOf(thing, identifier) is { } slot
                && table.IndexOf(document.ValuesOf(thing) ?? slot.Annotation(OntologyAnnotations.Column) ?? identifier) is >= 0 and var column
                && MayShow(labels, personal, HomeOf(document, thing), identifier, slot, table, column))
            {
                if (!facts.TryGetValue((table, column), out var known))
                {
                    facts[(table, column)] = known = Facts.Of(table, column);
                }

                targets.Add(new Target(thing, table, column, known, null));
            }
        }

        var left = maxComparisons;
        var found = new List<(OntologySuggestion Link, int Rank)>();
        foreach (var each in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var values = each.Facts.Values;
            if (each.Slot.Identifier == true || IsIdentifier(identifiers, each) || values.Count < IOntologySampleChecker.MinRowsToSuggest || each.Facts.Longest > MaxKeyLength
                || !(each.Facts.IsWhole || each.Facts.IsText) || (each.Facts.IsWhole && each.Facts.Largest <= MaxCounting && !LooksLikeKey(each.Detail) && !NamesAnOwner(each.Detail)))
            {
                continue;
            }

            (OntologySuggestion Link, int Rank)? best = null;
            foreach (var target in targets.Where(target => target.Column != each.Column || !ReferenceEquals(target.Table, each.Table)))
            {
                if ((left -= values.Count) < 0)
                {
                    break;
                }

                var matched = values.Count(target.Facts.Keys.Contains);
                if (matched < values.Count * MinMatch || (left -= each.Facts.Keys.Count) < 0 || each.Facts.Keys.Count(target.Facts.Keys.Contains) < MinTargets)
                {
                    continue;
                }

                var rank = (LooksLikeKey(each.Detail) || NamesAnOwner(each.Detail) ? 1 : 0) + (Holds(each.Detail, target.Thing) ? 2 : 0) + (NamesAnOwner(each.Detail) && target.Thing == each.Thing ? 1 : 0);
                var link = new OntologySuggestion(OntologySuggestionKind.Link, each.Thing, each.Detail, target.Thing, values.Count, each.Facts.Distinct, matched) { NeedsIdentifier = target.Suggested };
                if (best is not { } so || rank > so.Rank || (rank == so.Rank && matched > so.Link.Matched))
                {
                    best = (link, rank);
                }
            }

            if (best is { } chosen)
            {
                found.Add(chosen);
            }
        }

        return
        [
            .. found.OrderByDescending(each => Math.Min(each.Rank, 1)).ThenByDescending(each => (double)each.Link.Matched / each.Link.Checked)
                .ThenByDescending(each => each.Rank).Select(each => each.Link),
        ];
    }

    private static bool IsIdentifier(Dictionary<string, (Candidate Detail, OntologySuggestion Suggestion)> identifiers, Candidate each) =>
        identifiers.TryGetValue(each.Thing, out var identifier) && identifier.Detail.Detail == each.Detail;

    // A Confidential column, by any detail that reads it, and one whose values look personal, is never talked about.
    private static bool MayShow(OntologyColumnLabels labels, PersonalValues personal, OntologyTableKey home, string detail, OntologySlot slot, Table table, int column) =>
        LabelOf(labels, home, detail, slot, table.Columns[column]) != Sensitivity.Confidential
        && !SensitivitySuggested(detail, slot, table, column, personal);

    // EmpID, emp_no, OrderNumber, "country code".
    private static bool LooksLikeKey(string name) => KeyEndings.Any(ending => Plain(name).EndsWith(ending, StringComparison.OrdinalIgnoreCase));

    private static bool NamesAnOwner(string name) => OwnerWords.Any(word => Plain(name).Contains(word, StringComparison.OrdinalIgnoreCase));

    private static bool Holds(string detail, string thing) => Plain(detail).Contains(Plain(thing), StringComparison.OrdinalIgnoreCase);

    private static string Plain(string name) => name.Replace("_", string.Empty, StringComparison.Ordinal);

    private sealed record Candidate(string Thing, string Detail, OntologySlot Slot, Table Table, int Column, Facts Facts);

    private sealed record Target(string Thing, Table Table, int Column, Facts Facts, string? Suggested);

    /// <summary>What one column's values say, worked out once however many details read it.</summary>
    /// <param name="Values">The non-empty values as links compare them.</param>
    /// <param name="Keys">The different ones.</param>
    /// <param name="Distinct">How many differ as written.</param>
    /// <param name="IsWhole">Whether all are whole numbers.</param>
    /// <param name="IsText">Whether the column is text.</param>
    /// <param name="Largest">The largest number.</param>
    /// <param name="Longest">How many characters the longest value has.</param>
    private sealed record Facts(IReadOnlyList<string> Values, IReadOnlySet<string> Keys, int Distinct, bool IsWhole, bool IsText, decimal Largest, int Longest)
    {
        public static Facts Of(Table table, int column)
        {
            var cells = table.Rows.Select(row => row[column]).Where(value => !IsEmpty(value)).ToList();
            var values = cells.ConvertAll(value => OntologyLinkKey.Of(value)!);
            var numbers = cells.OfType<decimal>().ToList();
            return new Facts(
                values,
                values.ToHashSet(StringComparer.OrdinalIgnoreCase),
                cells.Select(value => Table.CellText(value).Trim()).Distinct(StringComparer.Ordinal).Count(),
                cells.Count > 0 && numbers.Count == cells.Count && numbers.TrueForAll(decimal.IsInteger),
                table.Columns[column].Type == ColumnType.Text,
                numbers.Count > 0 ? numbers.Max() : 0,
                values.Count > 0 ? values.Max(value => value.Length) : 0);
        }
    }
}
