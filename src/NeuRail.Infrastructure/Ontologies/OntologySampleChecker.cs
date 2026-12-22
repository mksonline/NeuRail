using System.Globalization;
using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.References;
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
internal sealed class OntologySampleChecker(IDataTableSource tables) : IOntologySampleChecker
{
    // Below this share a link's overlap is a warning.
    private const double LowOverlap = 0.5;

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
        var labels = new ColumnLabels(document);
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
                var column = table.IndexOf(slot.Annotation(OntologyAnnotations.Column) ?? detail);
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

    /// <inheritdoc />
    public async Task<OntologyPeek> PeekAsync(OntologyDocument document, string thing, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(thing);
        var found = document.Classes.Find(thing) ?? throw new WidgetException($"The ontology has no thing named {thing}.", "Pick a card on the map.");
        var column = document.ValuesOf(thing);
        var query = Query(found, column is null ? IOntologySampleChecker.PeekRows : IOntologySampleChecker.MaxRows)
            ?? throw new WidgetException($"{thing} doesn't say where it lives yet, so there's nothing to peek at.", "Draft it from a source, or set its source and table.");
        var table = await tables.ReadAsync(query, cancellationToken).ConfigureAwait(false);
        // A thing made from a column shows values that differ, not the first rows that repeat one.
        var rows = column is null ? table.Rows : table.IndexOf(column) is >= 0 and var index ? Distinct(table, index) : [];
        var labels = new ColumnLabels(document);
        return new OntologyPeek(thing, [.. rows.Take(IOntologySampleChecker.PeekRows).Select(row => Cells(document, labels, thing, table, row))]);
    }

    /// <summary>The cells of one row, in the thing's detail order, Confidential ones masked.</summary>
    private static IReadOnlyList<OntologyPeekCell> Cells(OntologyDocument document, ColumnLabels labels, string thing, Table table, IReadOnlyList<object?> row) =>
    [
        .. document.SlotNamesOf(thing)
            .Select(detail => (detail, slot: document.SlotOf(thing, detail)!))
            .Where(each => !document.IsLink(each.slot))
            .Select(each => (each.detail, index: table.IndexOf(each.slot.Annotation(OntologyAnnotations.Column) ?? each.detail), each.slot))
            .Where(each => each.index >= 0)
            .Select(each =>
            {
                var label = labels.On(thing, table.Columns[each.index], SensitivityOf(each.detail, each.slot, table.Columns[each.index]));
                var value = row[each.index];
                return new OntologyPeekCell(each.detail, IsEmpty(value) ? null : label == Sensitivity.Confidential ? OntologyPeekCell.Mask : Table.CellText(value), label);
            }),
    ];

    /// <summary>
    /// Whether an unlabelled detail's sample values suggest it is sensitive while it isn't Confidential: at least three values,
    /// and more than half of them look like emails, phone or card numbers, or government ids.
    /// </summary>
    internal static bool SensitivitySuggested(string detail, OntologySlot slot, Table table, int column, PersonalValues personal)
    {
        // A label a user set (or lowered, with FCH7601) is their call: only unlabelled details get the suggestion.
        if (OntologySensitivity.Label(slot) is not null || SensitivityOf(detail, slot, table.Columns[column]) == Sensitivity.Confidential)
        {
            return false;
        }

        return personal.In(table, column);
    }

    /// <summary>Which columns' values look personal, each looked at once per check: hundreds of things can read one table.</summary>
    internal sealed class PersonalValues
    {
        private readonly Dictionary<(Table Table, int Column), bool> _known = [];

        /// <summary>Whether a column's values look like emails, phone or card numbers, or government ids.</summary>
        /// <param name="table">The table.</param>
        /// <param name="column">The column's place in it.</param>
        /// <returns><see langword="true"/> when more than half of them do.</returns>
        public bool In(Table table, int column) =>
            _known.TryGetValue((table, column), out var looks) ? looks
            : _known[(table, column)] = SensitivityHints.LookSensitive(table.Rows.Select(row => row[column]).Where(value => !IsEmpty(value)).Take(IOntologySampleChecker.MaxRows).Select(Table.CellText));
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

    // A column several details read, of one thing or of several on the table, shows by the strictest of their labels. The
    // details are gathered once per document and each column's label worked out once: a thing can have thousands.
    internal sealed class ColumnLabels(OntologyDocument document)
    {
        private readonly Lazy<ILookup<(string Table, string Column), (string Detail, OntologySlot Slot)>> _details = new(() => document.Classes.Keys
            .Select(thing => (thing, table: TableOf(document, thing)))
            .Where(each => each.table is not null)
            .SelectMany(each => document.SlotNamesOf(each.thing).Select(detail => (each.table, detail, slot: document.SlotOf(each.thing, detail)!)))
            .Where(each => each.slot is not null)
            .Distinct()
            .ToLookup(each => (each.table!, (each.slot.Annotation(OntologyAnnotations.Column) ?? each.detail).ToUpperInvariant()), each => (each.detail, each.slot)));

        private readonly Dictionary<(string Table, string Column, Sensitivity? Own), Sensitivity> _labels = [];

        public Sensitivity On(string thing, TableColumn column, Sensitivity label)
        {
            if (TableOf(document, thing) is not { } table)
            {
                return label;
            }

            var key = (table, column.Name.ToUpperInvariant(), column.Sensitivity);
            if (!_labels.TryGetValue(key, out var strictest))
            {
                strictest = _details.Value[(key.table, key.Item2)].Aggregate(
                    Sensitivity.Public, (so, each) => SensitivityHints.Stricter(so, SensitivityOf(each.Detail, each.Slot, column)));
                _labels[key] = strictest;
            }

            return SensitivityHints.Stricter(label, strictest);
        }

        // The table's own name without its schema, as reads match it (Employees is dbo.Employees); a store's file by its whole name.
        private static string? TableOf(OntologyDocument document, string thing) =>
            document.HomeOf(thing) is not { } home ? null
            : $"{home.Source}|{(ReferenceSyntax.Store.HasReferences(home.Source) ? home.Table : home.Table.Split('.')[^1])}".ToUpperInvariant();
    }

    // The first row of each different, non-empty value of a column.
    private static IReadOnlyList<IReadOnlyList<object?>> Distinct(Table table, int column) =>
        [.. table.Rows.Where(row => !IsEmpty(row[column])).DistinctBy(row => Table.CellText(row[column]).Trim(), StringComparer.Ordinal)];

    // An identifier says which row is which, so it can't repeat or be empty. Compared as written: 007 and 7 differ.
    private static void CheckIdentifier(OntologyDocument document, string thing, Table table, List<ValidationIssue> issues)
    {
        var identifier = document.SlotNamesOf(thing).FirstOrDefault(detail => document.SlotOf(thing, detail)?.Identifier == true);
        if (identifier is null || table.IndexOf(document.SlotOf(thing, identifier)!.Annotation(OntologyAnnotations.Column) ?? identifier) is not (>= 0 and var column))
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
        OntologyDocument document, ColumnLabels labels, string thing, string link, int column, Table table, string target, Table targetTable, List<ValidationIssue> issues)
    {
        var key = document.SlotNamesOf(target).FirstOrDefault(detail => document.SlotOf(target, detail)?.Identifier == true);
        var made = document.ValuesOf(target);
        var keyColumn = made is not null ? targetTable.IndexOf(made)
            : key is null ? -1
            : targetTable.IndexOf(document.SlotOf(target, key)!.Annotation(OntologyAnnotations.Column) ?? key);
        var always = made is not null && keyColumn == column && ReferenceEquals(table, targetTable);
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
            : (IReadOnlyList<OntologyPeekCell>)[Shown(first), .. Cells(document, labels, target, targetTable, targets[Key(first)])];
        var match = new OntologyLinkMatch(thing, link, target, values.Count, matched, pair) { Empty = table.Rows.Count - values.Count, Always = always };

        // The link's value is the target's identifier: it shows only where both columns may.
        OntologyPeekCell Shown(object value)
        {
            var own = table.Columns[column];
            var label = labels.On(thing, own, SensitivityOf(link, document.SlotOf(thing, link)!, own));
            var there = targetTable.Columns[keyColumn];
            label = SensitivityHints.Stricter(label, labels.On(target, there, there.Sensitivity ?? Sensitivity.Internal));
            return new OntologyPeekCell(link, label == Sensitivity.Confidential ? OntologyPeekCell.Mask : Table.CellText(value), label);
        }
        if (target == thing && keyColumn >= 0 && document.SlotOf(thing, link)!.Multivalued != true)
        {
            var next = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in table.Rows.Where(row => !IsEmpty(row[keyColumn]) && !IsEmpty(row[column])))
            {
                next.TryAdd(Key(row[keyColumn]), Key(row[column]));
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
