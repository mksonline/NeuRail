using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.Validation;

namespace NeuRail.Infrastructure.Ontologies;

/// <content>Links: how many of a link's values find their target, and rows that lead back to themselves.</content>
internal sealed partial class OntologySampleChecker
{
    // Below this share a link's overlap is a warning.
    private const double LowOverlap = 0.5;

    private static OntologyLinkMatch Match(
        OntologyDocument document, OntologyColumnLabels labels, string thing, string link, int column, Table table, string target, Table targetTable, List<ValidationIssue> issues)
    {
        var key = document.IdentifierOf(target);
        var made = document.ValuesOf(target);
        var keyColumn = made is not null ? targetTable.IndexOf(made)
            : key is null ? -1
            : targetTable.IndexOf(OntologyNames.ColumnOf(key, document.SlotOf(target, key)!));
        var always = made is not null && keyColumn == column && ReferenceEquals(table, targetTable);
        var targets = new Dictionary<string, IReadOnlyList<object?>>(StringComparer.OrdinalIgnoreCase);
        if (keyColumn >= 0)
        {
            foreach (var row in targetTable.Rows.Where(row => !IsEmpty(row[keyColumn])))
            {
                targets.TryAdd(OntologyLinkKey.Of(row[keyColumn])!, row);
            }
        }

        var values = table.Rows.Select(row => row[column]).Where(value => !IsEmpty(value)).ToList();
        var matched = values.Count(value => targets.ContainsKey(OntologyLinkKey.Of(value)!));
        var first = values.FirstOrDefault(value => targets.ContainsKey(OntologyLinkKey.Of(value)!));
        IReadOnlyList<OntologyPeekCell>? pair = first is null
            ? null
            : [Shown(first), .. Cells(document, labels, target, targetTable, targets[OntologyLinkKey.Of(first)!])];
        var match = new OntologyLinkMatch(thing, link, target, values.Count, matched, pair) { Empty = table.Rows.Count - values.Count, Always = always };

        // The link's value is the target's identifier: it shows only where both columns may.
        OntologyPeekCell Shown(object value)
        {
            var own = table.Columns[column];
            var label = LabelOf(labels, HomeOf(document, thing), link, document.SlotOf(thing, link)!, own);
            var there = targetTable.Columns[keyColumn];
            label = SensitivityHints.Stricter(label, there.Sensitivity ?? Sensitivity.Internal);
            label = SensitivityHints.Stricter(label, labels.On(HomeOf(document, target), there.Name) ?? Sensitivity.Internal);
            return new OntologyPeekCell(link, label == Sensitivity.Confidential ? OntologyPeekCell.Mask : Table.CellText(value), label);
        }
        if (target == thing && keyColumn >= 0 && document.SlotOf(thing, link)!.Multivalued != true)
        {
            var next = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in table.Rows.Where(row => !IsEmpty(row[keyColumn]) && !IsEmpty(row[column])))
            {
                next.TryAdd(OntologyLinkKey.Of(row[keyColumn])!, OntologyLinkKey.Of(row[column])!);
            }

            if (CountInLoops(next) is > 0 and var looped)
            {
                issues.Add(ValidationIssue.Warning(
                        IssueCodes.OntologySelfLinkLoop,
                        $"Following {link}, {looped} of {table.Rows.Count} {thing} rows lead{(looped == 1 ? "s" : string.Empty)} back to {(looped == 1 ? "itself" : "themselves")}.",
                        $"Check {link} in the source: a chain of {thing} rows should end at one with no {link}.")
                    .AtPath($"classes.{thing}.{link}"));
            }
        }

        if (!always && values.Count > 0 && match.Ratio < LowOverlap)
        {
            issues.Add(ValidationIssue.Warning(
                    IssueCodes.OntologyLinkOverlapLow,
                    $"Only {Percent(matched, values.Count)} of {thing} rows find their {target}.",
                    keyColumn < 0
                        ? $"Give {target} an identifier detail, so the link knows what to match on."
                        : $"Check that {link} holds {target}'s {key}, or pick the detail it matches on.")
                .AtPath($"classes.{thing}.{link}"));
        }

        return match;
    }

    // Rows that lead back to themselves through a link from a thing to itself: each row points to at most one other, so
    // one walk that marks where it has been finds every loop.
    private static int CountInLoops(IReadOnlyDictionary<string, string> next)
    {
        var walked = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var looped = 0;
        var walk = 0;
        foreach (var start in next.Keys)
        {
            walk++;
            var at = start;
            while (at is not null && walked.TryAdd(at, walk))
            {
                at = next.GetValueOrDefault(at);
            }

            // The walk met its own trail: everything from there round to there again is the loop.
            if (at is not null && walked[at] == walk)
            {
                var first = at;
                do
                {
                    looped++;
                    at = next[at];
                }
                while (!string.Equals(at, first, StringComparison.OrdinalIgnoreCase));
            }
        }

        return looped;
    }
}
