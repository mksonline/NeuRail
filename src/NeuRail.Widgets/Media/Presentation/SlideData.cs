using System.Text.RegularExpressions;
using NeuRail.Widgets.Media.Shared;
using NeuRail.Core.Artifacts;
using NeuRail.Core.Data;
using NeuRail.Core.Services;
using NeuRail.Core.Storyboards;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;

namespace NeuRail.Widgets.Media.Presentation;

/// <summary>A slide's data: one table from its DATA lines, with each column's format.</summary>
/// <param name="Table">The table.</param>
/// <param name="Columns">Each column's source details, in the table's order.</param>
/// <param name="Sources">The DATA lines as NeuRail writes them.</param>
internal sealed record SlideTable(Table Table, IReadOnlyList<SourceColumn> Columns, IReadOnlyList<string> Sources);

/// <summary>Reads SOURCES files from the widget's store folder once per run, with FCH8101 and FCH8102.</summary>
internal sealed class WorkbookLoader(IDocumentStores stores, IWorkbookReader reader, string store, string folder)
{
    private readonly Dictionary<string, Workbook?> _books = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<StoreItem>? _listing;

    /// <summary>The largest workbook, in bytes.</summary>
    public const int MaxWorkbookBytes = 64 * 1024 * 1024;

    /// <summary>The most workbooks one deck reads, so a run holds a bounded number of them in memory.</summary>
    public const int MaxWorkbooks = 10;

    /// <summary>The SHA-256 of each file read, by file name, for artifact keys.</summary>
    public Dictionary<string, string> Hashes { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Reads the file behind a source alias, or reports why it can't and returns null.</summary>
    public async Task<Workbook?> GetAsync(StoryboardDocument storyboard, DataRef data, int slide, DeckFindings findings, CancellationToken cancellationToken)
    {
        if (storyboard.SourceFile(data.Alias) is not { } file)
        {
            var known = storyboard.Sources.Count == 0 ? "the storyboard has no SOURCES" : "SOURCES has " + string.Join(", ", storyboard.Sources.Select(source => source.Alias));
            findings.Error(slide, IssueCodes.SourceMissing, $"Slide {slide} uses \"{data.Alias}\" (line {data.Line}), but no file is linked under that name; {known}.", "Add the short name under SOURCES, such as Sales = Sales_Ops_2026.xlsx, or fix the DATA line.");
            return null;
        }

        if (_books.TryGetValue(file, out var cached))
        {
            return cached;
        }

        if (_books.Count >= MaxWorkbooks)
        {
            findings.Error(slide, IssueCodes.SourceFileMissing, $"Slide {slide} needs \"{file}\", but a deck reads at most {MaxWorkbooks} workbooks.", "Combine the data into fewer workbooks, or split the deck.");
            return null;
        }

        _books[file] = null;
        if (await FindAsync(file, cancellationToken) is not { } path)
        {
            findings.Error(slide, IssueCodes.SourceFileMissing, $"SOURCES names \"{file}\" for \"{data.Alias}\", but the folder \"{(folder.Length == 0 ? "/" : folder)}\" of \"{store}\" has no such file.", "Copy the file into the folder, or fix the file name under SOURCES.");
            return null;
        }

        if (!reader.Extensions.Contains(Path.GetExtension(path).ToLowerInvariant()))
        {
            findings.Error(slide, IssueCodes.SourceFileMissing, $"\"{file}\" isn't a workbook Presentation reads.", $"Use one of: {string.Join(", ", reader.Extensions)}.");
            return null;
        }

        using var copy = await ReadAllAsync(path, MaxWorkbookBytes, cancellationToken);
        Hashes[file] = ArtifactHash.Of(copy.GetBuffer().AsSpan(0, (int)copy.Length));
        copy.Position = 0;
        var book = await reader.ReadAsync(copy, file, cancellationToken);
        _books[file] = book;
        return book;
    }

    /// <summary>The store path of a file named in the storyboard, or null when the folder doesn't offer it.</summary>
    public async Task<string?> FindAsync(string file, CancellationToken cancellationToken)
    {
        var name = file.Replace('\\', '/').Trim('/');
        if (name.Length == 0 || name.Contains('/', StringComparison.Ordinal) || name is "." or "..")
        {
            return null;
        }

        _listing ??= await stores.ListAsync(store, folder, cancellationToken);
        return _listing.FirstOrDefault(item => !item.IsFolder && string.Equals(item.Path[(item.Path.LastIndexOf('/') + 1)..], name, StringComparison.OrdinalIgnoreCase))?.Path;
    }

    /// <summary>
    /// Reads a file found with <see cref="FindAsync"/> into memory, stopping one buffer past <paramref name="maxBytes"/>
    /// so a huge file is never held whole.
    /// </summary>
    public async Task<MemoryStream> ReadAllAsync(string path, int maxBytes, CancellationToken cancellationToken)
    {
        var copy = new MemoryStream();
        await using var content = await stores.OpenReadAsync(store, path, cancellationToken);
        var buffer = new byte[81920];
        int read;
        while ((read = await content.ReadAsync(buffer, cancellationToken)) > 0)
        {
            copy.Write(buffer, 0, read);
            if (copy.Length > maxBytes)
            {
                await copy.DisposeAsync();
                throw new WidgetException($"\"{path[(path.LastIndexOf('/') + 1)..]}\" is larger than {maxBytes / (1024 * 1024)} MB.", "Remove what the deck doesn't need from it, or split it into smaller files.");
            }
        }

        copy.Position = 0;
        return copy;
    }
}

/// <summary>
/// Turns a slide's DATA lines into one table (spec "Combining sources", "Aggregation defaults"): columns matched (exact,
/// insensitive, closest with FCH8105), uncached formulas stopped (FCH8104), Total rows left out (FCH8108), and two or
/// more sources aggregated to the key's level and joined on MATCH ON or the one shared column (FCH8106), with unmatched
/// keys counted (FCH8107). Rates are never summed: averaged with weights (FCH8109).
/// </summary>
internal sealed partial class SlideData(WorkbookLoader loader, DeckFindings findings)
{
    private readonly HashSet<string> _totalsReported = new(StringComparer.OrdinalIgnoreCase);

    public static string Subject(int slide) => $"slide-{slide:00}";

    /// <summary>The artifact subject of one question about a slide, such as <c>slide-03.sales-region</c>: one decision each.</summary>
    public static string Subject(int slide, string question)
    {
        var prefix = Subject(slide) + ".";
        return prefix + ArtifactNames.Slug(question, ArtifactNames.MaxSubjectLength - prefix.Length, "column");
    }

    public async Task<SlideTable?> ResolveAsync(StoryboardDocument storyboard, StoryboardSlide slide, CancellationToken cancellationToken)
    {
        if (slide.Data.Count == 0)
        {
            return null;
        }

        var parts = new List<(DataRef Data, SourceTable Source, List<int> Picked)>();
        foreach (var data in slide.Data)
        {
            if (await loader.GetAsync(storyboard, data, slide.Number, findings, cancellationToken) is not { } book
                || Source(book, data, slide.Number) is not { } source)
            {
                continue;
            }

            var picked = new List<int>();
            foreach (var column in data.Columns)
            {
                if (Match(slide.Number, data, source, column) is { } index && !picked.Contains(index))
                {
                    picked.Add(index);
                }
            }

            if (picked.Count > 0)
            {
                CheckSource(slide.Number, data, source, picked);
                parts.Add((data, source, picked));
            }
        }

        if (findings.HasErrors || parts.Count == 0)
        {
            return null;
        }

        return parts.Count == 1 ? Project(parts[0].Data, parts[0].Source, parts[0].Picked) : Join(slide, parts);
    }

    private SourceTable? Source(Workbook book, DataRef data, int slide)
    {
        if (book.Area(data.Sheet) is { } area && book.Sheet(area.Sheet) is { } areaSheet)
        {
            return SourceTable.Read(areaSheet, area.Area);
        }

        if (book.Sheet(data.Sheet) is { } sheet)
        {
            return SourceTable.Read(sheet, null);
        }

        if (book.Sheets.Count == 1 && string.Equals(Path.GetExtension(book.FileName), ".csv", StringComparison.OrdinalIgnoreCase))
        {
            return SourceTable.Read(book.Sheets[0], null);
        }

        var names = book.Sheets.Select(known => known.Name).Concat(book.Tables.Select(table => table.Name)).Concat(book.Names.Select(name => name.Name));
        findings.Error(slide, IssueCodes.ColumnMissing, $"Slide {slide}: no sheet, Excel Table or named range \"{data.Sheet}\" in {data.Alias} ({book.FileName}). Found: {string.Join(", ", names.Take(30))}.", "Write the sheet's name as it is in the workbook after the source's short name.");
        return null;
    }

    private int? Match(int slide, DataRef data, SourceTable source, string column)
    {
        var headers = source.Headers;
        var match = ColumnMatcher.Find(column, headers);
        if (match.Kind is MatchKind.Exact or MatchKind.Insensitive)
        {
            return match.Index;
        }

        var where = $"{data.Alias}{DataRef.Separator}{data.Sheet}";
        var inference = new Inference(Subject(slide, $"{data.Alias}-{column}"), "column-match", $"Which column is \"{column}\" in {where}?", match.Index >= 0 ? headers[match.Index] : null, "rule:closest-match@1")
        {
            Confidence = match.Score,
            Alternatives = [.. match.Alternatives.Select(alternative => new InferenceAlternative(alternative.Name, alternative.Score))],
            Evidence = [new InferenceEvidence("storyboard", $"line {data.Line}: DATA: {data}"), new InferenceEvidence("headers", string.Join(", ", headers.Take(20)))],
            Anchor = ArtifactHash.OfText(column + "\n" + string.Join("\n", headers)),
            Warning = match.Kind == MatchKind.Closest ? IssueCodes.ColumnFuzzy : IssueCodes.ColumnMissing,
        };
        var resolution = findings.Decide(inference);
        switch (resolution.Applied)
        {
            case { ReplacesValue: true } correction when headers.ToList().FindIndex(header => string.Equals(header, correction.Value, StringComparison.OrdinalIgnoreCase)) is var index and >= 0:
                return index;
            case { Action: OverrideAction.Reject }:
                findings.Error(slide, IssueCodes.RejectedGuess, $"Slide {slide}: you rejected the guess for \"{column}\" in {where}, and the sheet's headers haven't changed since.", "Fix the DATA line or the sheet's headers, or drop the rejection in the Decisions tab.");
                return null;
            case { Action: OverrideAction.Confirm } when match.Index >= 0:
                return match.Index;
        }

        if (match.Kind == MatchKind.Closest)
        {
            findings.Warning(slide, IssueCodes.ColumnFuzzy, $"Slide {slide}: used \"{headers[match.Index]}\" for \"{column}\" in {where}.", "Write the header as it is in the sheet, or confirm the match in the Decisions tab.");
            return match.Index;
        }

        var hint = ColumnMatcher.Suggest(column, headers) is { } suggestion ? $" Did you mean \"{suggestion}\"?" : string.Empty;
        findings.Error(slide, IssueCodes.ColumnMissing, $"Slide {slide}: no column \"{column}\" in {where}. Columns found: {string.Join(", ", headers.Take(30))}.{hint}", "Write the column's header as it is in the sheet; sub-columns are written Revenue › Actual.");
        return null;
    }

    // Uncached formulas in the columns used stop the run; Total rows are left out with a warning, once per sheet.
    private void CheckSource(int slide, DataRef data, SourceTable source, List<int> picked)
    {
        if (source.Uncached.FirstOrDefault(entry => picked.Contains(entry.Column)) is { Cell: { } cell })
        {
            findings.Error(slide, IssueCodes.FormulaUncached, $"{data.Alias}{DataRef.Separator}{source.Sheet}, cell {cell.Reference}: value missing (a formula saved without its result, often a link to another workbook).", "Open the workbook in Excel, recalculate and save it, then run again.");
        }

        if (source.Totals.Count > 0 && _totalsReported.Add(data.Alias + "\n" + source.Sheet))
        {
            var rows = string.Join(", ", source.Totals.Take(5).Select(total => $"row {total.Row} (\"{total.Label}\")"));
            findings.Warning(slide, IssueCodes.TotalsExcluded, $"{data.Alias}{DataRef.Separator}{source.Sheet}: ignored {rows}.", "Nothing to do: totals are computed from the rows.");
        }
    }

    private static SlideTable Project(DataRef data, SourceTable source, List<int> picked)
    {
        var columns = picked.Select(index => source.Columns[index]).ToList();
        var rows = source.Rows.Select(row => (IReadOnlyList<object?>)[.. picked.Select(index => row[index])]).ToList();
        return new SlideTable(Build(Name(data), columns, rows), columns, [data.ToString()]);
    }

    private SlideTable? Join(StoryboardSlide slide, List<(DataRef Data, SourceTable Source, List<int> Picked)> parts)
    {
        var keys = Keys(slide, parts);
        if (keys is null)
        {
            return null;
        }

        // Each source aggregated to the key's level, so one-to-many rows never double-count.
        var grouped = parts.Select((part, i) => Aggregate(slide.Number, part.Data, part.Source, keys[i], part.Picked)).ToList();
        var years = grouped.All(group => group.Rows.Keys.Any(key => key.Contains('|', StringComparison.Ordinal)));
        string Align(string key) => years ? key : key.Split('|')[0];
        var baseRows = grouped[0].Rows.GroupBy(entry => Align(entry.Key)).ToDictionary(group => group.Key, group => group.First().Value, StringComparer.Ordinal);
        var order = grouped[0].Order.Select(Align).Distinct().ToList();
        var keyName = parts[0].Source.Columns[keys[0]].Name;
        var columns = new List<SourceColumn> { parts[0].Source.Columns[keys[0]] with { Type = ColumnType.Text } };
        columns.AddRange(grouped[0].Columns);
        var others = new List<Dictionary<string, object?[]>>();
        for (var i = 1; i < grouped.Count; i++)
        {
            var rows = grouped[i].Rows.GroupBy(entry => Align(entry.Key)).ToDictionary(group => group.Key, group => group.First().Value, StringComparer.Ordinal);
            others.Add(rows);
            foreach (var column in grouped[i].Columns)
            {
                var label = columns.Any(known => string.Equals(known.Name, column.Name, StringComparison.OrdinalIgnoreCase)) ? $"{parts[i].Data.Alias} {column.Name}" : column.Name;
                columns.Add(column with { Name = label.Length > TableLimits.MaxNameLength ? label[..TableLimits.MaxNameLength] : label });
            }

            var unmatched = rows.Keys.Count(key => !baseRows.ContainsKey(key));
            var missing = baseRows.Keys.Count(key => !rows.ContainsKey(key));
            if (unmatched > 0)
            {
                findings.Warning(slide.Number, IssueCodes.JoinUnmatched, $"Slide {slide.Number}: {unmatched} {parts[i].Data.Alias} row{(unmatched == 1 ? string.Empty : "s")} had no matching {keyName}.", "Check that both sources write the key the same way.");
            }

            if (missing > 0)
            {
                findings.Warning(slide.Number, IssueCodes.JoinUnmatched, $"Slide {slide.Number}: {missing} {parts[0].Data.Alias} row{(missing == 1 ? string.Empty : "s")} had no matching {keyName} in {parts[i].Data.Alias}.", "Check that both sources write the key the same way.");
            }
        }

        var table = new List<IReadOnlyList<object?>>();
        foreach (var key in order)
        {
            var row = new List<object?> { grouped[0].Display[key] };
            row.AddRange(baseRows[key]);
            for (var i = 0; i < others.Count; i++)
            {
                row.AddRange(others[i].TryGetValue(key, out var values) ? values : new object?[grouped[i + 1].Columns.Count]);
            }

            table.Add(row);
        }

        var name = string.Join(" + ", parts.Select(part => part.Data.Alias));
        return new SlideTable(Build(name, columns, table), columns, [.. parts.Select(part => part.Data.ToString())]);
    }

    // The key column of each source: MATCH ON (one name, or "a = b"), else the one column all sources share (FCH8106).
    private int[]? Keys(StoryboardSlide slide, List<(DataRef Data, SourceTable Source, List<int> Picked)> parts)
    {
        var keys = new int[parts.Count];
        if (slide.MatchOn is { Length: > 0 } matchOn)
        {
            var names = matchOn.Split('=', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < parts.Count; i++)
            {
                var wanted = names[Math.Min(i, names.Length - 1)];
                var match = ColumnMatcher.Find(wanted, parts[i].Source.Headers);
                if (match.Kind is MatchKind.None)
                {
                    findings.Error(slide.Number, IssueCodes.ColumnMissing, $"Slide {slide.Number}: MATCH ON \"{wanted}\" isn't a column of {parts[i].Data.Alias}{DataRef.Separator}{parts[i].Source.Sheet}. Columns found: {string.Join(", ", parts[i].Source.Headers.Take(30))}.", "Write the column both sources share, or \"Quarter = Period\" when their names differ.");
                    return null;
                }

                keys[i] = match.Index;
            }

            return keys;
        }

        var shared = parts.Select(part => part.Picked.Select(index => ColumnMatcher.Normalize(part.Source.Columns[index].Name)).ToHashSet())
            .Aggregate((a, b) => [.. a.Intersect(b)]);
        var inference = new Inference(Subject(slide.Number), "join", $"Which column joins {string.Join(" and ", parts.Select(part => part.Data.Alias))}?", shared.Count == 1 ? shared.First() : null, "rule:one-shared-column@1")
        {
            Confidence = shared.Count == 1 ? 0.7 : 0,
            Evidence = [.. parts.Select(part => new InferenceEvidence("storyboard", $"line {part.Data.Line}: DATA: {part.Data}"))],
            Anchor = ArtifactHash.OfText(string.Join("\n", parts.Select(part => part.Data.ToString()))),
            Warning = IssueCodes.JoinInferred,
        };
        var resolution = findings.Decide(inference);
        var chosen = resolution.Applied is { ReplacesValue: true, Value: { } value } ? ColumnMatcher.Normalize(value) : shared.Count == 1 ? shared.First() : null;
        if (resolution.Applied is { Action: OverrideAction.Reject } || chosen is null)
        {
            var why = shared.Count == 0 ? "they share no column" : $"they share several columns ({string.Join(", ", shared)})";
            findings.Error(slide.Number, IssueCodes.JoinInferred, $"Slide {slide.Number} combines {string.Join(" and ", parts.Select(part => part.Data.Alias))} without MATCH ON, and {why}.", "Add MATCH ON: and the column both sources share, such as MATCH ON: Quarter.");
            return null;
        }

        for (var i = 0; i < parts.Count; i++)
        {
            keys[i] = parts[i].Source.Columns.ToList().FindIndex(column => ColumnMatcher.Normalize(column.Name) == chosen);
            if (keys[i] < 0)
            {
                findings.Error(slide.Number, IssueCodes.ColumnMissing, $"Slide {slide.Number}: \"{chosen}\" isn't a column of {parts[i].Data.Alias}.", "Fix the correction in the Decisions tab, or add MATCH ON.");
                return null;
            }
        }

        if (resolution.Applied is null)
        {
            findings.Warning(slide.Number, IssueCodes.JoinInferred, $"Slide {slide.Number}: matched the sources on \"{parts[0].Source.Columns[keys[0]].Name}\".", "Add MATCH ON to say so, or confirm it in the Decisions tab.");
        }

        return keys;
    }

    // Rows grouped by their normalized key: amounts summed, rates averaged with weights (FCH8109), other values kept from the first row.
    private (Dictionary<string, object?[]> Rows, List<string> Order, Dictionary<string, object?> Display, List<SourceColumn> Columns) Aggregate(
        int slide, DataRef data, SourceTable source, int key, List<int> picked)
    {
        var valueColumns = picked.Where(index => index != key).ToList();
        var weight = valueColumns.FirstOrDefault(index => source.Columns[index] is { Type: ColumnType.Number, IsRate: false }, -1);
        var groups = new Dictionary<string, List<object?[]>>(StringComparer.Ordinal);
        var order = new List<string>();
        var display = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var row in source.Rows)
        {
            if (Key(row[key]) is not { } normalized)
            {
                continue;
            }

            if (!groups.TryGetValue(normalized, out var list))
            {
                groups[normalized] = list = [];
                order.Add(normalized);
                display[normalized.Split('|')[0]] = SourceTable.AsText(row[key]);
                display.TryAdd(normalized, SourceTable.AsText(row[key]));
            }

            list.Add(row);
        }

        var weighted = false;
        var result = new Dictionary<string, object?[]>(StringComparer.Ordinal);
        foreach (var (normalized, rows) in groups)
        {
            var values = new object?[valueColumns.Count];
            for (var v = 0; v < valueColumns.Count; v++)
            {
                var index = valueColumns[v];
                var column = source.Columns[index];
                if (column.Type != ColumnType.Number || rows.Count == 1)
                {
                    values[v] = rows[0][index];
                }
                else if (!column.IsRate)
                {
                    values[v] = rows.Select(row => row[index] as decimal?).Where(value => value is not null).Sum();
                }
                else
                {
                    weighted = true;
                    var pairs = rows.Select(row => (Value: row[index] as decimal?, Weight: weight >= 0 ? row[weight] as decimal? ?? 0 : 1)).Where(pair => pair.Value is not null).ToList();
                    var total = pairs.Sum(pair => pair.Weight);
                    values[v] = pairs.Count == 0 ? null : total == 0 ? pairs.Average(pair => pair.Value!.Value) : pairs.Sum(pair => pair.Value!.Value * pair.Weight) / total;
                }
            }

            result[normalized] = values;
        }

        if (weighted)
        {
            var by = weight >= 0 ? $"weighted by {source.Columns[weight].Name}" : "as a plain average";
            findings.Warning(slide, IssueCodes.RateWeighted, $"Slide {slide}: rates in {data.Alias}{DataRef.Separator}{source.Sheet} were averaged {by} to join on {source.Columns[key].Name}.", "Add the rate's numerator and denominator to the sheet if the average should be recomputed instead.");
        }

        return (result, order, display, [.. valueColumns.Select(index => source.Columns[index])]);
    }

    /// <summary>A join key: trimmed and case-folded; quarters as <c>q3</c> or <c>q3|2026</c>, so "Q3" and "Q3 2026" align.</summary>
    internal static string? Key(object? value)
    {
        if (SourceTable.AsText(value) is not { } text)
        {
            return null;
        }

        var key = string.Join(' ', text.Trim().ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (key.Length == 0)
        {
            return null;
        }

        if (QuarterPattern().Match(key) is { Success: true } quarter)
        {
            var year = quarter.Groups["year"].Success ? quarter.Groups["year"].Value : quarter.Groups["year2"].Value;
            return year.Length > 0 ? $"q{quarter.Groups["q"].Value}|{year}" : $"q{quarter.Groups["q"].Value}";
        }

        return key;
    }

    private static string Name(DataRef data)
    {
        var name = $"{data.Alias}{DataRef.Separator}{data.Sheet}";
        return name.Length > TableLimits.MaxNameLength ? name[..TableLimits.MaxNameLength] : name;
    }

    private static Table Build(string name, List<SourceColumn> columns, List<IReadOnlyList<object?>> rows) =>
        new(name, [.. columns.Select(column => new TableColumn(column.Name, column.Type))], rows.Count > TableLimits.MaxRows ? rows[..TableLimits.MaxRows] : rows);

    [GeneratedRegex(@"^(?:(?<year2>\d{4})\s*[-/ ]?\s*)?q(?<q>[1-4])(?:\s*[-/ ]?\s*(?<year>\d{4}))?$", RegexOptions.CultureInvariant)]
    private static partial Regex QuarterPattern();
}
