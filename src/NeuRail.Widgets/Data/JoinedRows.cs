using System.Globalization;
using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.Widgets;

namespace NeuRail.Widgets.Data;

/// <summary>
/// A joined table (R6.13): one row per thing, with what its links find beside it. A row whose link finds nothing stays,
/// and where two rows share the ID a link looks for, none is picked. A column starts with the label its read gave it and
/// only goes up: both sides of a link hold the same value, so they take the stricter label.
/// </summary>
/// <param name="Table">The table.</param>
/// <param name="Matches">What each link found, in the plan's order.</param>
/// <param name="Notes">Why the table may be less than it seems: counts and names of things and links, never a value.</param>
internal sealed record JoinedRows(Table Table, IReadOnlyList<JoinMatch> Matches, IReadOnlyList<string> Notes)
{
    /// <summary>Joins the things read.</summary>
    /// <param name="plan">The plan.</param>
    /// <param name="tables">Each thing's read, labelled, by the thing's name.</param>
    /// <returns>The joined table.</returns>
    /// <exception cref="WidgetException">A table's columns aren't the ones planned: it changed while it was read.</exception>
    public static JoinedRows Join(JoinPlan plan, IReadOnlyDictionary<string, Table> tables)
    {
        var reads = plan.Things.ToDictionary(thing => thing.Key, thing => new ThingRows(thing.Value, tables[thing.Key]), StringComparer.Ordinal);
        var root = new Part(string.Empty, reads[plan.Root], [.. Enumerable.Range(0, tables[plan.Root].Rows.Count)]);
        var (parts, matches, notes) = (new Dictionary<JoinLink, Part>(ReferenceEqualityComparer.Instance), new List<JoinMatch>(), new List<string>());
        if (root.Read.Table.Truncated)
        {
            notes.Add(string.Create(CultureInfo.InvariantCulture, $"{plan.Root} has more rows than the {root.Rows.Length:N0} that were read, so the rest are missing."));
        }

        foreach (var link in plan.Links)
        {
            var from = link.By is null ? root : parts[link.By];
            var (part, match) = Follow(link, from, reads[link.To.Name]);
            parts[link] = part;
            matches.Add(match);
            if (match.Repeated > 0)
            {
                notes.Add(string.Create(CultureInfo.InvariantCulture, $"{match.Repeated:N0} {link.From.Name} {(match.Repeated == 1 ? "row has" : "rows have")} a {link.Name} whose ID more than one {link.To.Name} has, so none was picked."));
            }
        }

        notes.AddRange(plan.Links.Select(link => link.To).Distinct().Where(to => to.Name != plan.Root && reads[to.Name].Table.Truncated)
            .Select(to => string.Create(CultureInfo.InvariantCulture, $"{to.Name} has more rows than the {reads[to.Name].Table.Rows.Count:N0} that were read, so a match may be missing.")));
        notes.AddRange(reads.Values.SelectMany(read => read.Gone.Select(column => $"{read.Thing.Name} no longer has the column {column}, so nothing of it is here.")));
        Raise(plan, root, parts);
        return new JoinedRows(Build(plan, root, parts, notes), matches, notes);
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

        return new Table(Table.NameFrom(plan.Root), columns, rows) { Truncated = root.Read.Table.Truncated };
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

        public int[] Rows { get; } = rows;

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
    }

    // A thing's rows, found by their ID: the one written the same way first, else the one with the same number.
    private sealed class ThingRows
    {
        public const int Empty = -1;
        public const int Missing = -2;
        public const int Repeated = -3;

        private readonly Lazy<(Dictionary<string, int> Written, Dictionary<string, int> Same)> _ids;

        public ThingRows(JoinThing thing, Table table)
        {
            (Thing, Table) = (thing, table);
            if (!thing.IsFile && table.Columns.Count != Math.Min(thing.Columns.Count, TableLimits.MaxColumns))
            {
                throw new WidgetException($"The columns of {thing.Name} changed while they were read.", "Run again.");
            }

            _ids = new(() => Index(IndexOf(thing.IdColumn!)));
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
