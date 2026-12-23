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
/// required details that are empty (FCH7301), links whose values don't find their target (FCH7302), sources that
/// can't be read (FCH7303), identifiers that repeat (FCH7305) and rows that lead back to themselves (FCH7306). It counts
/// the values of a thing made from a column, and suggests what the values show (<see cref="OntologySuggestionFinder"/>). No message holds a value. Peek reads a few rows and masks Confidential details before they leave the server.
/// </summary>
/// <param name="tables">The table reader: read-only connections, row and time caps, the caller's workspace only.</param>
internal sealed partial class OntologySampleChecker(IDataTableSource tables) : IOntologySampleChecker
{
    // The most details and links one check looks at, inherited ones counted for each thing: 500 things can each inherit 2,000.
    internal const int MaxDetails = 10_000;

    /// <inheritdoc />
    public async Task<OntologySampleReport> CheckAsync(OntologyDocument document, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        var read = new Dictionary<string, Table?>(StringComparer.OrdinalIgnoreCase);
        var issues = new List<ValidationIssue>();
        var links = new List<OntologyLinkMatch>();
        var values = new List<OntologyValueCount>();
        var labels = new OntologyColumnLabels(document);
        var personal = new PersonalValues();
        var rows = new Dictionary<string, Table>(StringComparer.Ordinal);
        var looked = 0;
        foreach (var (name, thing) in document.Classes)
        {
            var table = await ReadAsync(name, thing, read, issues, cancellationToken).ConfigureAwait(false);
            if (table is null)
            {
                continue;
            }

            rows[name] = table;

            // A thing made from a column is its values, not the table's rows, so the row rules don't apply to it.
            var only = document.ValuesOf(name);
            if (only is not null && table.IndexOf(only) is >= 0 and var own)
            {
                values.Add(new OntologyValueCount(name, table.Columns[own].Name, Distinct(table, own).Count, table.Truncated));
            }
            else if (only is null)
            {
                CheckIdentifier(document, name, table, issues);
            }

            foreach (var detail in document.SlotNamesOf(name))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (++looked > MaxDetails)
                {
                    issues.Add(ValidationIssue.Warning(
                        IssueCodes.OntologySampleUnreadable,
                        $"The check stopped at {name}: it looks at {MaxDetails} details and links at most.",
                        "Split the ontology, or give things fewer inherited details.").AtPath($"classes.{name}"));
                    return new OntologySampleReport(links, issues) { Values = values };
                }

                var slot = document.SlotOf(name, detail)!;
                var column = table.IndexOf(OntologyNames.ColumnOf(detail, slot));
                if (column < 0)
                {
                    continue;
                }

                if (only is null && slot.Required == true && table.Rows.Count > 0)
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
                if (!document.IsLink(slot) && SensitivitySuggested(detail, slot, table, column, personal))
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
                    links.Add(Match(document, labels, name, detail, column, table, slot.Range!, targetTable, issues));
                }
            }
        }

        var (suggestions, tooFew) = OntologySuggestionFinder.Find(document, rows, personal, cancellationToken);
        return new OntologySampleReport(links, issues) { Values = values, Suggestions = suggestions, TooFewRows = tooFew };
    }

    // The first row of each different, non-empty value of a column.
    private static IReadOnlyList<IReadOnlyList<object?>> Distinct(Table table, int column) =>
        [.. table.Rows.Where(row => !IsEmpty(row[column])).DistinctBy(row => Table.CellText(row[column]).Trim(), StringComparer.Ordinal)];

    // An identifier says which row is which, so it can't repeat or be empty. Compared as written: 007 and 7 differ.
    private static void CheckIdentifier(OntologyDocument document, string thing, Table table, List<ValidationIssue> issues)
    {
        var identifier = document.IdentifierOf(thing);
        if (identifier is null || table.IndexOf(OntologyNames.ColumnOf(identifier, document.SlotOf(thing, identifier)!)) is not (>= 0 and var column))
        {
            return;
        }

        var empty = table.Rows.Count(row => IsEmpty(row[column]));
        var repeats = table.Rows.Count - empty - Distinct(table, column).Count;
        if (empty + repeats > 0)
        {
            var problems = new[] { repeats > 0 ? $"{repeats} repeat another row's {identifier}" : null, empty > 0 ? $"{empty} {(empty == 1 ? "has" : "have")} none" : null };
            issues.Add(ValidationIssue.Warning(
                    IssueCodes.OntologyIdentifierNotUnique,
                    $"{identifier} doesn't say which {thing} is which: of {table.Rows.Count} rows read, {string.Join(" and ", problems.OfType<string>())}.",
                    $"Pick another detail as {thing}'s identifier, or fix those rows in the source. Until then a link to {thing} may find the wrong row.")
                .AtPath($"classes.{thing}.{identifier}"));
        }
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

    internal static bool IsEmpty(object? value) => value is null || (value is string text && string.IsNullOrWhiteSpace(text));

    // Numbers compare by value ("7" and 7.0 match), text by its trimmed form.
    internal static string Key(object? value) => value switch
    {
        decimal number => number.ToString("G29", CultureInfo.InvariantCulture),
        double number => ((decimal)number).ToString("G29", CultureInfo.InvariantCulture),
        long or int => Convert.ToDecimal(value, CultureInfo.InvariantCulture).ToString("G29", CultureInfo.InvariantCulture),
        string text when decimal.TryParse(text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var number) => number.ToString("G29", CultureInfo.InvariantCulture),
        _ => Table.CellText(value).Trim(),
    };

    private static string Percent(int part, int whole) => (Math.Round(100.0 * part / whole)).ToString("0", CultureInfo.InvariantCulture) + "%";
}
