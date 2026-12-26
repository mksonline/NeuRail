using System.Globalization;
using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.Widgets;

namespace NeuRail.Widgets.Data;

/// <summary>
/// A joined table (R6.13): one row per thing, with what its links find beside it. A row whose link finds nothing stays,
/// and where two rows share the ID a link looks for, none is picked; or, for a Hub (R10.16), the row is given once for
/// each of them. A column starts with the label its read gave it and only goes up: both sides of a link hold the same
/// value, so they take the stricter label.
/// </summary>
/// <param name="Table">The table.</param>
/// <param name="Matches">What each link found, in the plan's order.</param>
/// <param name="Notes">Why the table may be less than it seems: counts and names of things and links, never a value.</param>
internal sealed record JoinedRows(Table Table, IReadOnlyList<JoinMatch> Matches, IReadOnlyList<string> Notes)
{
    /// <summary>The thing each row is about.</summary>
    public string Root { get; init; } = string.Empty;

    /// <summary>The things whose rows are in the table, the row's own first.</summary>
    public IReadOnlyList<string> Things { get; init; } = [];

    /// <summary>Joins the things read.</summary>
    /// <param name="plan">The plan.</param>
    /// <param name="tables">Each thing's read, labelled, by the thing's name.</param>
    /// <param name="expand">
    /// What a row becomes when several rows share the ID its link looks for: one row for each of them
    /// (<see langword="true"/>, R10.16), or one row with none picked.
    /// </param>
    /// <returns>The joined table.</returns>
    /// <exception cref="WidgetException">A table's columns aren't the ones planned: it changed while it was read.</exception>
    public static JoinedRows Join(JoinPlan plan, IReadOnlyDictionary<string, Table> tables, bool expand = false)
    {
        var reads = plan.Things.ToDictionary(thing => thing.Key, thing => new ThingRows(thing.Value, tables[thing.Key]), StringComparer.Ordinal);
        var root = new Part(string.Empty, reads[plan.Root], [.. Enumerable.Range(0, tables[plan.Root].Rows.Count)]);
        var (parts, matches, notes) = (new Dictionary<JoinLink, Part>(ReferenceEqualityComparer.Instance), new List<JoinMatch>(), new List<string>());
        if (root.Read.Table.Truncated)
        {
            notes.Add($"Only {root.Read.Table.Cut} of {plan.Root} were read, so the rest are missing.");
        }

        // How many rows a cut left out is known only for the first cut of rows that were all read.
        var cut = false;
        long? uncut = null;

        // A link with a Confidential column on either side hides which row a row links to: which department someone is
        // in, or whose pay row this is. Everything found along it tells that (the department's name, the amount beside
        // a name), so it is Confidential too, and so is everything further out.
        var hidden = new HashSet<JoinLink>(ReferenceEqualityComparer.Instance);
        foreach (var link in plan.Links)
        {
            var from = link.By is null ? root : parts[link.By];
            var (part, match) = Follow(link, from, reads[link.To.Name]);
            parts[link] = part;
            matches.Add(match);
            if (from.LabelOf(from.Read.IndexOf(link.Column)) == Sensitivity.Confidential
                || part.LabelOf(part.Read.IndexOf(link.To.IdColumn!)) == Sensitivity.Confidential
                || (link.By is not null && hidden.Contains(link.By)))
            {
                hidden.Add(link);
            }

            if (hidden.Contains(link) && match.Repeated > 0)
            {
                // No row for each match, and no count: how many rows share a hidden ID says something of it.
                notes.Add($"Some {link.From.Name} rows have a {link.Name} whose ID more than one {link.To.Name} has, so none was picked.");
            }
            else if (expand && match.Repeated > 0)
            {
                // One row for each row that shares the ID: every part that stands beside the rows is given again with it.
                var (origin, found, all) = Expand(from, part, reads[link.To.Name], link);
                foreach (var each in parts.Values.Append(root))
                {
                    each.Rows = each == part ? found : [.. origin.Select(row => each.Rows[row])];
                }

                // Said always, not only when cut: a total of the repeated side's own columns counts them once per match.
                notes.Add(string.Create(
                    CultureInfo.InvariantCulture,
                    $"{match.Repeated:N0} {link.From.Name} {(match.Repeated == 1 ? "row has" : "rows have")} a {link.Name} that several {link.To.Name} rows share, so each is here once for every one of them: a total of {link.From.Name}'s own columns counts it more than once."));
                if (all > origin.Length)
                {
                    uncut = cut || root.Read.Table.Truncated ? null : all;
                    cut = true;
                    var here = uncut is null ? string.Create(CultureInfo.InvariantCulture, $"the first {origin.Length:N0} rows") : string.Create(CultureInfo.InvariantCulture, $"{origin.Length:N0} of {all:N0} rows");
                    notes.Add(string.Create(CultureInfo.InvariantCulture, $"Only {here} are here: a table holds {TableLimits.MaxRows:N0} rows, and {link.From.Name}'s {link.Name} finds several {link.To.Name} rows for one row."));
                }
            }
            else if (match.Repeated > 0)
            {
                notes.Add(string.Create(CultureInfo.InvariantCulture, $"{match.Repeated:N0} {link.From.Name} {(match.Repeated == 1 ? "row has" : "rows have")} a {link.Name} whose ID more than one {link.To.Name} has, so none was picked."));
            }
        }

        notes.AddRange(plan.Links.Select(link => link.To).Distinct().Where(to => to.Name != plan.Root && reads[to.Name].Table.Truncated)
            .Select(to => $"Only {reads[to.Name].Table.Cut} of {to.Name} were read, so a match may be missing."));
        notes.AddRange(reads.Values.SelectMany(read => read.Gone.Select(column => $"{read.Thing.Name} no longer has the column {column}, so nothing of it is here.")));
        Raise(plan, root, parts);
        foreach (var part in hidden.Select(link => parts[link]))
        {
            part.RaiseAll(Sensitivity.Confidential);
        }

        var table = Build(plan, root, parts, notes);
        return new JoinedRows(!cut ? table : new Table(table.Name, table.Columns, table.Rows, table.Sources) { Truncated = true, TotalRows = uncut }, matches, notes)
        {
            Root = plan.Root,
            Things = [.. plan.Things.Keys],
        };
    }

    // The rows after a link that finds several rows for one: for each new row the row it comes from, and the row found.
    private static (int[] Origin, int[] Found, long All) Expand(Part from, Part part, ThingRows to, JoinLink link)
    {
        var column = from.Read.IndexOf(link.Column);
        var (origin, found, all) = (new List<int>(part.Rows.Length), new List<int>(part.Rows.Length), 0L);
        for (var r = 0; r < part.Rows.Length; r++)
        {
            if (part.Rows[r] == ThingRows.Repeated && origin.Count >= TableLimits.MaxRows)
            {
                // Past the limit the rows are only counted.
                all += to.CountAll(from.Read.Table.Rows[from.Rows[r]][column]);
                continue;
            }

            IReadOnlyList<int> rows = part.Rows[r] == ThingRows.Repeated ? to.FindAll(from.Read.Table.Rows[from.Rows[r]][column]) : [part.Rows[r]];
            all += rows.Count;
            foreach (var row in rows.Take(TableLimits.MaxRows - origin.Count))
            {
                origin.Add(r);
                found.Add(row);
            }
        }

        return ([.. origin], [.. found], all);
    }

    private static (Part Part, JoinMatch Match) Follow(JoinLink link, Part from, ThingRows to)
    {
        var column = from.Read.IndexOf(link.Column);
        var (checkedRows, matched, repeated) = (0, 0, 0);
        var rows = new int[from.Rows.Length];
        for (var r = 0; r < rows.Length; r++)
        {
            var value = from.Rows[r] < 0 || column < 0 ? null : from.Read.Table.Rows[from.Rows[r]][column];
            rows[r] = to.Find(value);
            checkedRows += rows[r] == ThingRows.Empty ? 0 : 1;
            matched += rows[r] >= 0 ? 1 : 0;
            repeated += rows[r] == ThingRows.Repeated ? 1 : 0;
        }

        return (new Part(link.Prefix, to, rows), new JoinMatch(link, checkedRows, matched, repeated));
    }

    // The two sides of a link hold one value, and one value can be the key of several links, one after another: the labels
    // are taken over until none changes, which is at most once per link.
    private static void Raise(JoinPlan plan, Part root, Dictionary<JoinLink, Part> parts)
    {
        for (var changed = true; changed;)
        {
            changed = false;
            foreach (var link in plan.Links)
            {
                var (from, to) = (link.By is null ? root : parts[link.By], parts[link]);
                var (key, id) = (from.Read.IndexOf(link.Column), to.Read.IndexOf(link.To.IdColumn!));
                var label = Stricter(from.LabelOf(key), to.LabelOf(id));
                changed |= from.Raise(key, label);
                changed |= to.Raise(id, label);
            }

            foreach (var files in parts.Values.Append(root).Where(part => part.Read.Thing.IsFolder))
            {
                // A file's name is its name without the ending too, and its place spells both.
                var (name, file) = (files.Read.IndexOf(StoreFolder.Name), files.Read.IndexOf(StoreFolder.File));
                var label = Stricter(files.LabelOf(name), files.LabelOf(file));
                changed |= files.Raise(name, label);
                changed |= files.Raise(file, label);
                changed |= files.Raise(files.Read.IndexOf(StoreFolder.Link), label);
            }
        }
    }

    private static Table Build(JoinPlan plan, Part root, Dictionary<JoinLink, Part> parts, List<string> notes)
    {
        var (columns, cells, used) = (new List<TableColumn>(), new List<(Part Part, int Column)>(), new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        foreach (var part in plan.Links.Select(link => parts[link]).Prepend(root))
        {
            var shown = Shown(part).ToList();
            var fits = Math.Min(shown.Count, TableLimits.MaxColumns - columns.Count);
            foreach (var (name, column) in shown.Take(fits))
            {
                var read = part.Read.Table.Columns[column];
                columns.Add(read with { Name = Unique(name, used), Sensitivity = part.LabelOf(column) });
                cells.Add((part, column));
            }

            if (fits < shown.Count)
            {
                var left = shown.Count - fits;
                notes.Add(string.Create(CultureInfo.InvariantCulture, $"A table holds {TableLimits.MaxColumns} columns, so {left} {(left == 1 ? "column" : "columns")} of {(part == root ? plan.Root : part.Prefix)} {(left == 1 ? "is" : "are")} left out."));
            }
        }

        var rows = new object?[root.Rows.Length][];
        for (var r = 0; r < rows.Length; r++)
        {
            rows[r] = [.. cells.Select(cell => cell.Part.Rows[r] < 0 ? null : cell.Part.Read.Table.Rows[cell.Part.Rows[r]][cell.Column])];
        }

        return new Table(Table.NameFrom(plan.Root), columns, rows) { Truncated = root.Read.Table.Truncated, TotalRows = root.Read.Table.TotalRows };
    }

    /// <summary>
    /// The columns a plan's joined table has, before anything is read: for a tool that must name them to a model
    /// (R10.17). A file's read can lack a column the ontology names; the table then has one less.
    /// </summary>
    /// <param name="plan">The plan.</param>
    /// <returns>The names, in the table's order.</returns>
    public static IReadOnlyList<string> ColumnsOf(JoinPlan plan)
    {
        var (names, used) = (new List<string>(), new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        foreach (var (prefix, thing) in plan.Links.Select(link => (link.Prefix, link.To)).Prepend((string.Empty, plan.Things[plan.Root])))
        {
            var details = thing.Details.Where(detail => thing.IsFile || thing.Reads(detail.Column)).Select(detail => detail.Name);
            var shown = prefix.Length == 0 ? details : thing.IsFolder ? [prefix] : details.Select(detail => $"{prefix}_{detail}");
            names.AddRange(shown.Take(TableLimits.MaxColumns - names.Count).ToList().Select(name => Unique(name, used)));
        }

        return names;
    }

    // A file is one column, its link, called as the link that finds it: photo.
    private static IEnumerable<(string Name, int Column)> Shown(Part part)
    {
        var details = part.Read.Thing.Details.Select(detail => (detail.Name, Column: part.Read.IndexOf(detail.Column))).Where(detail => detail.Column >= 0).ToList();
        if (part.Prefix.Length == 0)
        {
            return details;
        }

        var file = part.Read.Thing.IsFolder ? part.Read.IndexOf(StoreFolder.Link) : -1;
        return file >= 0 ? [(part.Prefix, file)] : details.Select(detail => ($"{part.Prefix}_{detail.Name}", detail.Column));
    }

    private static string Unique(string wanted, HashSet<string> used)
    {
        // Names formulas can write, as a read gives them.
        var name = new string([.. wanted.Select(c => char.IsLetterOrDigit(c) ? c : '_')]);
        name = name.Length > TableLimits.MaxNameLength ? name[..TableLimits.MaxNameLength] : name;
        var candidate = name;
        for (var n = 2; !used.Add(candidate); n++)
        {
            var suffix = string.Create(CultureInfo.InvariantCulture, $"_{n}");
            candidate = name[..Math.Min(name.Length, TableLimits.MaxNameLength - suffix.Length)] + suffix;
        }

        return candidate;
    }

    /// <summary>The stricter of two labels. No label is the source's own, which Public would lower, so it stays none.</summary>
    /// <param name="a">One label.</param>
    /// <param name="b">The other.</param>
    /// <returns>The label.</returns>
    public static Sensitivity? Stricter(Sensitivity? a, Sensitivity? b)
    {
        if (a is { } one && b is { } other)
        {
            return SensitivityHints.Stricter(one, other);
        }

        return (a ?? b) is { } only and > Sensitivity.Public ? only : null;
    }

    // Where one thing stands beside the rows: which of its rows each has, and its columns' labels there.
    private sealed class Part(string prefix, ThingRows read, int[] rows)
    {
        private readonly Sensitivity?[] _labels = [.. read.Table.Columns.Select(column => column.Sensitivity)];

        public string Prefix { get; } = prefix;

        public ThingRows Read { get; } = read;

        public int[] Rows { get; set; } = rows;

        public Sensitivity? LabelOf(int column) => column < 0 ? null : _labels[column];

        // A label never falls: null only says that nobody labelled the column.
        public bool Raise(int column, Sensitivity? label)
        {
            if (column < 0 || label is null || Stricter(_labels[column], label) is not { } raised || raised == _labels[column])
            {
                return false;
            }

            _labels[column] = raised;
            return true;
        }

        public void RaiseAll(Sensitivity label)
        {
            for (var column = 0; column < _labels.Length; column++)
            {
                Raise(column, label);
            }
        }
    }

    // A thing's rows, found by their ID: the one written the same way first, else the one with the same number.
    private sealed class ThingRows
    {
        public const int Empty = -1;
        public const int Missing = -2;
        public const int Repeated = -3;

        private readonly Lazy<(Dictionary<string, int> Written, Dictionary<string, int> Same)> _ids;
        private readonly Lazy<(ILookup<string, int> Written, ILookup<string, int> Same)> _all;

        public ThingRows(JoinThing thing, Table table)
        {
            (Thing, Table) = (thing, table);
            if (!thing.IsFile && table.Columns.Count != Math.Min(thing.Columns.Count, TableLimits.MaxColumns))
            {
                throw new WidgetException($"The columns of {thing.Name} changed while they were read.", "Run again.");
            }

            _ids = new(() => Index(IndexOf(thing.IdColumn!)));
            _all = new(All);
        }

        public JoinThing Thing { get; }

        public Table Table { get; }

        /// <summary>The confirmed columns a file doesn't have any more; a database refuses such a read.</summary>
        public IEnumerable<string> Gone => Thing.IsFile && Table.Columns.Count < TableLimits.MaxColumns ? Thing.Columns.Where(column => IndexOf(column) < 0) : [];

        public int IndexOf(string column) => Thing.IndexOf(Table, column);

        public int Find(object? value)
        {
            if (OntologyLinkKey.Of(value) is not { } key)
            {
                return Empty;
            }

            var (written, same) = _ids.Value;
            return written.TryGetValue(Text(value), out var row) || same.TryGetValue(key, out row) ? row : Missing;
        }

        /// <summary>Every row with the ID, for a value <see cref="Find"/> calls repeated: those written the same way, else those with the same number.</summary>
        public IReadOnlyList<int> FindAll(object? value)
        {
            var (written, same) = _all.Value;
            return written[Text(value)].ToList() is { Count: > 0 } exact ? exact : [.. same[OntologyLinkKey.Of(value) ?? string.Empty]];
        }

        /// <summary>How many rows <see cref="FindAll"/> gives, without making the list.</summary>
        public int CountAll(object? value)
        {
            var (written, same) = _all.Value;
            return written[Text(value)].Count() is > 0 and var exact ? exact : same[OntologyLinkKey.Of(value) ?? string.Empty].Count();
        }

        private (ILookup<string, int> Written, ILookup<string, int> Same) All()
        {
            var column = IndexOf(Thing.IdColumn!);
            var rows = Enumerable.Range(0, column < 0 ? 0 : Table.Rows.Count).Where(row => OntologyLinkKey.Of(Table.Rows[row][column]) is not null).ToList();
            return (rows.ToLookup(row => Text(Table.Rows[row][column]), StringComparer.Ordinal), rows.ToLookup(row => OntologyLinkKey.Of(Table.Rows[row][column])!, StringComparer.Ordinal));
        }

        private static string Text(object? value) => Table.CellText(value).Trim();

        private (Dictionary<string, int> Written, Dictionary<string, int> Same) Index(int column)
        {
            var (written, same) = (new Dictionary<string, int>(StringComparer.Ordinal), new Dictionary<string, int>(StringComparer.Ordinal));
            for (var r = 0; column >= 0 && r < Table.Rows.Count; r++)
            {
                if (OntologyLinkKey.Of(Table.Rows[r][column]) is { } key)
                {
                    var text = Text(Table.Rows[r][column]);
                    written[text] = written.ContainsKey(text) ? Repeated : r;
                    same[key] = same.ContainsKey(key) ? Repeated : r;
                }
            }

            return (written, same);
        }
    }
}

/// <summary>What a link of a joined table found.</summary>
/// <param name="Link">The link.</param>
/// <param name="Checked">The rows that have a value to look for.</param>
/// <param name="Matched">Those that found one row.</param>
/// <param name="Repeated">Those whose value several rows have as their ID, so none was picked.</param>
internal sealed record JoinMatch(JoinLink Link, int Checked, int Matched, int Repeated);
