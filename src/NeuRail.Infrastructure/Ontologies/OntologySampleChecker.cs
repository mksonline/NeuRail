using System.Globalization;
using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;

namespace NeuRail.Infrastructure.Ontologies;

/// <summary>
/// Checks an ontology on real data (spec §5.5 layer 4) by reading each thing's table whole, at most
/// <see cref="IOntologySampleChecker.MaxRows"/> rows, through the same <see cref="IDataTableSource"/> a Data Table uses:
/// required details that are empty (FCH7301), links whose values don't find their target (FCH7302) and sources that
/// can't be read (FCH7303). Peek reads a few rows and masks Confidential details before they leave the server.
/// </summary>
/// <param name="tables">The table reader: read-only connections, row and time caps, the caller's workspace only.</param>
internal sealed class OntologySampleChecker(IDataTableSource tables) : IOntologySampleChecker
{
    // Below this share a link's overlap is a warning.
    private const double LowOverlap = 0.5;

    /// <inheritdoc />
    public async Task<OntologySampleReport> CheckAsync(OntologyDocument document, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        var read = new Dictionary<string, Table?>(StringComparer.OrdinalIgnoreCase);
        var issues = new List<ValidationIssue>();
        var links = new List<OntologyLinkMatch>();
        foreach (var (name, thing) in document.Classes)
        {
            var table = await ReadAsync(name, thing, read, issues, cancellationToken).ConfigureAwait(false);
            if (table is null)
            {
                continue;
            }

            foreach (var detail in document.SlotNamesOf(name))
            {
                var slot = document.SlotOf(name, detail)!;
                var column = table.IndexOf(slot.Annotation(OntologyAnnotations.Column) ?? detail);
                if (column < 0)
                {
                    continue;
                }

                if (slot.Required == true && table.Rows.Count > 0)
                {
                    var empty = table.Rows.Count(row => IsEmpty(row[column]));
                    if (empty > 0)
                    {
                        issues.Add(ValidationIssue.Warning(
                                IssueCodes.OntologySampleRuleBroken,
                                $"{Percent(empty, table.Rows.Count)} of {name} rows have no {detail}, but every {name} needs one.",
                                $"Make {detail} optional, or fix the empty rows in the source.")
                            .AtPath($"classes.{name}.{detail}"));
                    }
                }

                // Suggestions from values (spec §5.5b): emails, phone or card numbers under a detail that isn't
                // Confidential. The message names the detail only, never a value.
                if (!document.IsLink(slot) && SensitivitySuggested(detail, slot, table, column))
                {
                    issues.Add(ValidationIssue.Warning(
                            IssueCodes.OntologyValuesLookSensitive,
                            $"{name}'s {detail} looks like personal data (emails, phone or card numbers), but isn't Confidential.",
                            $"Mark it Confidential (type \"mark {detail} confidential\"), so its values are masked wherever they are shown.")
                        .AtPath($"classes.{name}.{detail}"));
                }

                if (document.IsLink(slot) && document.Classes.Find(slot.Range!) is { } target
                    && await ReadAsync(slot.Range!, target, read, issues, cancellationToken).ConfigureAwait(false) is { } targetTable)
                {
                    links.Add(Match(document, name, detail, column, table, slot.Range!, targetTable, issues));
                }
            }
        }

        return new OntologySampleReport(links, issues);
    }

    /// <inheritdoc />
    public async Task<OntologyPeek> PeekAsync(OntologyDocument document, string thing, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(thing);
        var found = document.Classes.Find(thing) ?? throw new WidgetException($"The ontology has no thing named {thing}.", "Pick a card on the map.");
        var query = Query(found, IOntologySampleChecker.PeekRows)
            ?? throw new WidgetException($"{thing} doesn't say where it lives yet, so there's nothing to peek at.", "Draft it from a source, or set its source and table.");
        var table = await tables.ReadAsync(query, cancellationToken).ConfigureAwait(false);
        return new OntologyPeek(thing, [.. table.Rows.Take(IOntologySampleChecker.PeekRows).Select(row => Cells(document, thing, table, row))]);
    }

    /// <summary>The cells of one row, in the thing's detail order, Confidential ones masked.</summary>
    internal static IReadOnlyList<OntologyPeekCell> Cells(OntologyDocument document, string thing, Table table, IReadOnlyList<object?> row) =>
    [
        .. document.SlotNamesOf(thing)
            .Select(detail => (detail, slot: document.SlotOf(thing, detail)!))
            .Where(each => !document.IsLink(each.slot))
            .Select(each => (each.detail, index: table.IndexOf(each.slot.Annotation(OntologyAnnotations.Column) ?? each.detail), each.slot))
            .Where(each => each.index >= 0)
            .Select(each =>
            {
                var label = SensitivityOf(each.detail, each.slot, table.Columns[each.index]);
                var value = row[each.index];
                return new OntologyPeekCell(each.detail, IsEmpty(value) ? null : label == Sensitivity.Confidential ? OntologyPeekCell.Mask : Table.CellText(value), label);
            }),
    ];

    /// <summary>
    /// Whether an unlabelled detail's sample values suggest it is sensitive while it isn't Confidential: at least three values,
    /// and more than half of them look like emails, phone or card numbers, or government ids.
    /// </summary>
    internal static bool SensitivitySuggested(string detail, OntologySlot slot, Table table, int column)
    {
        // A label a user set (or lowered, with FCH7601) is their call: only unlabelled details get the suggestion.
        if (OntologySensitivity.Label(slot) is not null || SensitivityOf(detail, slot, table.Columns[column]) == Sensitivity.Confidential)
        {
            return false;
        }

        return SensitivityHints.LookSensitive(table.Rows.Select(row => row[column]).Where(value => !IsEmpty(value)).Take(IOntologySampleChecker.MaxRows).Select(Table.CellText));
    }

    /// <summary>
    /// A detail's label: the ontology's <c>neurail.sensitivity</c>, the column's own label, or Confidential when its name
    /// looks personal or secret (<see cref="SensitivityHints"/>); otherwise the column's own label, or Internal.
    /// </summary>
    internal static Sensitivity SensitivityOf(string detail, OntologySlot slot, TableColumn column)
    {
        var labelled = OntologySensitivity.Label(slot);
        if (labelled == Sensitivity.Confidential || column.Sensitivity == Sensitivity.Confidential)
        {
            return Sensitivity.Confidential;
        }

        return labelled ?? (OntologySensitivity.Of(detail, slot) == Sensitivity.Confidential || SensitivityHints.IsSensitiveName(column.Name)
            ? Sensitivity.Confidential
            : column.Sensitivity ?? Sensitivity.Internal);
    }

    // How a thing's table is read: its source as neurail.source names it, the whole table, capped. The check labels
    // each column from the ontology it is checking (SensitivityOf), so the read doesn't tag by hints (DEC-108): a hint
    // would hide the FCH7304 suggestion and mask a detail the ontology lowered with a reason.
    private static DataTableQuery? Query(OntologyClass thing, int maxRows) =>
        thing.Annotation(OntologyAnnotations.Source) is { Length: > 0 } source && thing.Annotation(OntologyAnnotations.Table) is { Length: > 0 } table
            ? OntologyContextPackBuilder.QueryFor(source, table, maxRows) is { } query ? query with { TagByHints = false } : null
            : null;

    private async Task<Table?> ReadAsync(
        string name, OntologyClass thing, Dictionary<string, Table?> read, List<ValidationIssue> issues, CancellationToken cancellationToken)
    {
        if (Query(thing, IOntologySampleChecker.MaxRows) is not { } query)
        {
            return null;
        }

        var key = $"{query.Connection.Name}|{query.Store}|{query.Path}|{query.Sheet}|{query.Table}";
        if (read.TryGetValue(key, out var known))
        {
            return known;
        }

        try
        {
            read[key] = await tables.ReadAsync(query, cancellationToken).ConfigureAwait(false);
        }
        catch (WidgetException exception)
        {
            read[key] = null;
            issues.Add(ValidationIssue.Warning(
                    IssueCodes.OntologySampleUnreadable,
                    $"NeuRail couldn't read {name}'s data to check it: {exception.Message}",
                    exception.Recommendation ?? "Check its source and table.")
                .AtPath($"classes.{name}"));
        }

        return read[key];
    }

    private static OntologyLinkMatch Match(
        OntologyDocument document, string thing, string link, int column, Table table, string target, Table targetTable, List<ValidationIssue> issues)
    {
        var key = document.SlotNamesOf(target).FirstOrDefault(detail => document.SlotOf(target, detail)?.Identifier == true);
        var keyColumn = key is null ? -1 : targetTable.IndexOf(document.SlotOf(target, key)!.Annotation(OntologyAnnotations.Column) ?? key);
        var targets = new Dictionary<string, IReadOnlyList<object?>>(StringComparer.OrdinalIgnoreCase);
        if (keyColumn >= 0)
        {
            foreach (var row in targetTable.Rows.Where(row => !IsEmpty(row[keyColumn])))
            {
                targets.TryAdd(Key(row[keyColumn]), row);
            }
        }

        var values = table.Rows.Select(row => row[column]).Where(value => !IsEmpty(value)).ToList();
        var matched = values.Count(value => targets.ContainsKey(Key(value)));
        var first = values.FirstOrDefault(value => targets.ContainsKey(Key(value)));
        var pair = first is null
            ? null
            : (IReadOnlyList<OntologyPeekCell>)[new OntologyPeekCell(link, Table.CellText(first)), .. Cells(document, target, targetTable, targets[Key(first)])];
        var match = new OntologyLinkMatch(thing, link, target, values.Count, matched, pair);
        if (values.Count > 0 && match.Ratio < LowOverlap)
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

    private static bool IsEmpty(object? value) => value is null || (value is string text && string.IsNullOrWhiteSpace(text));

    // Numbers compare by value ("7" and 7.0 match), text by its trimmed form.
    private static string Key(object? value) => value switch
    {
        decimal number => number.ToString("G29", CultureInfo.InvariantCulture),
        double number => ((decimal)number).ToString("G29", CultureInfo.InvariantCulture),
        long or int => Convert.ToDecimal(value, CultureInfo.InvariantCulture).ToString("G29", CultureInfo.InvariantCulture),
        string text when decimal.TryParse(text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var number) => number.ToString("G29", CultureInfo.InvariantCulture),
        _ => Table.CellText(value).Trim(),
    };

    private static string Percent(int part, int whole) => (Math.Round(100.0 * part / whole)).ToString("0", CultureInfo.InvariantCulture) + "%";
}
