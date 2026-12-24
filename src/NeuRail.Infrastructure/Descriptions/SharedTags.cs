using System.Globalization;
using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Tables;

namespace NeuRail.Infrastructure.Descriptions;

/// <summary>
/// The Confidential columns NeuRail knows of the tables a read may touch, from every earlier read of them (R6.4): by
/// their values, as stored, and by their names. Where a read's table may be one of several, the tags of all of them count.
/// </summary>
internal sealed class SharedTags
{
    private readonly Dictionary<string, SensitivityHintReason> _tags = new(StringComparer.OrdinalIgnoreCase);
    // Words that give a column's value without its name: SQL Server's for its row and identity columns, and SQLite's
    // full-text functions, which take a column by its number.
    private static readonly string[] Unnamed = ["ROWGUIDCOL", "IDENTITYCOL", "$ROWGUID", "$IDENTITY", "highlight", "snippet"];

    // SQLite's names for a whole-number key.
    private static readonly string[] RowIds = ["rowid", "oid", "_rowid_"];

    private readonly HashSet<string> _keys = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, HashSet<string>> _byReadName = new(StringComparer.OrdinalIgnoreCase);

    // What people marked Confidential, which nothing an ontology states lowers.
    private readonly HashSet<string> _raised = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The tags of some descriptions.</summary>
    /// <param name="rows">The descriptions.</param>
    /// <param name="raised">The columns a person marked Confidential, as the source writes them.</param>
    public SharedTags(IEnumerable<SourceDescription> rows, IEnumerable<string>? raised = null)
    {
        _raised.UnionWith(raised ?? []);
        AddNames([.. _raised]);
        foreach (var row in rows)
        {
            var described = DescribedColumn.Read(row.Columns);
            var columns = described.Select(column => column.Name).ToList();
            _keys.UnionWith(described.Where(column => column.Key).Select(column => column.Name));
            foreach (var name in columns.Where(name => SensitivityHints.IsSensitiveName(name) || SensitivityHints.IsSensitiveName(TableBuilder.NameOf(name))))
            {
                _tags.TryAdd(name, SensitivityHintReason.Name);
            }

            foreach (var name in SourceDescriptionStore.TagsOf(row))
            {
                _tags.TryAdd(name, SensitivityHintReason.Values);
            }

            AddNames(columns);
        }
    }

    private SharedTags(IReadOnlyList<string> columns) => AddNames(columns);

    /// <summary>No tags.</summary>
    public static SharedTags None { get; } = new(Array.Empty<string>());

    /// <summary>An object's columns with no tags, to tell which column a read's name means.</summary>
    /// <param name="structure">The object.</param>
    /// <returns>The columns.</returns>
    public static SharedTags Of(SourceStructure structure) => new([.. structure.Columns.Select(column => column.Name)]);

    /// <summary>Whether no column is known to be Confidential.</summary>
    public bool IsEmpty => _tags.Count == 0 && _raised.Count == 0;

    /// <summary>Why a column of the source is tagged.</summary>
    /// <param name="column">The column, as the source writes it.</param>
    /// <returns>The reason, or <see langword="null"/> when it isn't.</returns>
    public SensitivityHintReason? ReasonOf(string column) => _tags.TryGetValue(column, out var reason) ? reason : null;

    /// <summary>Whether a column of a whole read is known to be Confidential.</summary>
    /// <param name="column">The column, as the read names it.</param>
    /// <param name="stated">Columns whose sensitivity an ontology states, which wins.</param>
    /// <param name="isPart">Whether the read may leave out columns, as under an ontology, so a name that is a place says nothing.</param>
    /// <returns><see langword="true"/> when it is.</returns>
    public bool Holds(string column, IReadOnlySet<string> stated, bool isPart) => IsRaised(column)
        || (!stated.Contains(column)
            && (isPart && TableBuilder.IsPlace(column) ? _tags.Keys.Where(name => TableBuilder.IsPlace(TableBuilder.NameOf(name))) : Sources(column).Where(_tags.ContainsKey))
                .Any(name => !stated.Contains(name)));

    /// <summary>
    /// Every name a query can write for a Confidential column, and the names a read gives it (<c>Unit Price</c> is read as
    /// <c>Unit_Price</c>), with the words that give its value without a name. Names are compared without case.
    /// </summary>
    /// <param name="stated">Columns whose sensitivity an ontology states, which wins.</param>
    /// <returns>The names.</returns>
    public HashSet<string> Names(IReadOnlySet<string> stated)
    {
        var tagged = _tags.Keys.Where(name => !stated.Contains(name)).Concat(_raised).ToList();
        var names = tagged.SelectMany(name => new[] { name, TableBuilder.NameOf(name) }).ToHashSet(LooseNames.Instance);
        names.UnionWith(tagged.Count > 0 ? Unnamed : []);
        names.UnionWith(tagged.Exists(_keys.Contains) ? RowIds : []);
        return names;
    }

    /// <summary>The source's columns that a column of a whole read may be.</summary>
    /// <param name="column">The column, as the read names it.</param>
    /// <returns>Their names as the source writes them; the column's own name when none is known.</returns>
    public IEnumerable<string> Sources(string column) => _byReadName.TryGetValue(column, out var names) ? names : [column];

    /// <summary>Whether every column of a read is one of the described ones.</summary>
    /// <param name="table">The read.</param>
    /// <returns><see langword="true"/> when none is new.</returns>
    public bool Knows(Table table) => table.Columns.All(column => _byReadName.ContainsKey(column.Name));

    private bool IsRaised(string column) => Sources(column).Any(_raised.Contains) || MayBeRaisedByPlace(column) || MayBeRaisedByNumber(column);

    // A column the read named by its place, when no description says which it is.
    private bool MayBeRaisedByPlace(string column) =>
        TableBuilder.IsPlace(column) && _raised.Any(name => TableBuilder.IsPlace(TableBuilder.NameOf(name)));

    // A column the read numbered: Unit_Price_2 may be any that reads as Unit_Price.
    private bool MayBeRaisedByNumber(string column)
    {
        var at = column.LastIndexOf('_');
        return at > 0 && column[(at + 1)..].All(char.IsAsciiDigit)
            && _raised.Any(name => string.Equals(TableBuilder.NameOf(name), column[..at], StringComparison.OrdinalIgnoreCase));
    }

    private void AddNames(IReadOnlyList<string> columns)
    {
        foreach (var (read, name) in ReadNames(columns))
        {
            (_byReadName.TryGetValue(read, out var names) ? names : _byReadName[read] = new(StringComparer.Ordinal)).Add(name);
        }
    }

    // A read makes a column's name fit for formulas, and numbers the ones that then are the same. Which number a column
    // gets depends on which columns were read with it, so each may be any of its group.
    private static IEnumerable<(string Read, string Name)> ReadNames(IReadOnlyList<string> columns)
    {
        foreach (var (read, name) in TableBuilder.NamesOf(columns).Zip(columns))
        {
            yield return (read, name);
        }

        foreach (var group in columns.GroupBy(TableBuilder.NameOf, StringComparer.OrdinalIgnoreCase))
        {
            foreach (var name in group)
            {
                yield return (group.Key, name);
                for (var n = 2; n <= group.Count(); n++)
                {
                    yield return (group.Key + "_" + n.ToString(CultureInfo.InvariantCulture), name);
                }
            }
        }
    }

    private sealed class LooseNames : IEqualityComparer<string>
    {
        public static readonly LooseNames Instance = new();

        public bool Equals(string? x, string? y) => x is null || y is null ? x == y : OntologyTableKey.Fold(x) == OntologyTableKey.Fold(y);

        public int GetHashCode(string obj) => StringComparer.Ordinal.GetHashCode(OntologyTableKey.Fold(obj));
    }
}
