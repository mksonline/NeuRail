using System.Text;
using NeuRail.Core.Data;
using NeuRail.Core.References;

namespace NeuRail.Core.Ontology;

/// <summary>
/// A source, a table or file, and a sheet written one way: the key every sensitivity label is found by. Two spellings a
/// read takes for one table (<c>/hr\pay.csv</c> and <c>hr/pay.csv</c>, <c>dbo.pay</c> and <c>pay</c>) have one key, so a
/// label can't be missed by how its table is written. Where a spelling doesn't say which table it is, keys are the same or
/// <see cref="MayBe"/> says so, and the stricter label counts. It is for labels only: it never says what may be read.
/// </summary>
public readonly record struct OntologyTableKey
{
    private static readonly char[] Quotes = ['[', ']', '"', '`'];

    private OntologyTableKey(string source, string table, string? sheet)
    {
        Source = source;
        Table = table;
        Sheet = sheet;
    }

    /// <summary>The source: a database credential's name, or a store's reference.</summary>
    public string Source { get; }

    /// <summary>The table's own name without its schema, or the file's path in its store.</summary>
    public string Table { get; }

    /// <summary>The sheet of a workbook, empty when none is named; <see langword="null"/> for anything else.</summary>
    public string? Sheet { get; }

    /// <summary>The key of a table, as <c>neurail.source</c> and <c>neurail.table</c> name it.</summary>
    /// <param name="source">The source: a database credential's name, or a text with a <c>$store:</c> reference.</param>
    /// <param name="table">The table, or the file's path in the store, with its sheet for a workbook.</param>
    /// <returns>The key.</returns>
    public static OntologyTableKey Of(string source, string table)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(table);
        if (!ReferenceSyntax.Store.HasReferences(source))
        {
            return new(SourceOf(source), Fold(Trim(table.Split('.')[^1], Quotes)), null);
        }

        // As a read takes it apart (OntologyContextPackBuilder.QueryFor, StoreFileReader.Locate, StorePaths): the sheet
        // first, then the path. A workbook with a blank sheet is read by its first one, and only the file knows which.
        var (path, sheet) = SheetPath.Split(table);
        path = Trim(path.Replace('\\', '/'), '/');
        return new(SourceOf(source), Fold(path), SheetPath.IsWorkbook(path) ? Fold(sheet ?? string.Empty) : null);
    }

    /// <summary>The key of a thing's table.</summary>
    /// <param name="document">The ontology.</param>
    /// <param name="thing">The thing.</param>
    /// <returns>The key, or <see langword="null"/> when the thing is unknown or names no source or table.</returns>
    public static OntologyTableKey? Of(OntologyDocument document, string thing)
    {
        ArgumentNullException.ThrowIfNull(document);
        return document.HomeOf(thing) is { } home ? Of(home.Source, home.Table) : null;
    }

    /// <summary>The key of a thing that has no table yet: nothing reads it, so it is no table's key, whatever the thing is called.</summary>
    /// <param name="thing">The thing's name.</param>
    /// <returns>The key.</returns>
    public static OntologyTableKey Nowhere(string thing)
    {
        ArgumentNullException.ThrowIfNull(thing);
        // A source is trimmed, so none is a line break.
        return new("\n", thing, null);
    }

    /// <summary>A source written one way: a read opens the one store a text refers to, whatever else the text says.</summary>
    /// <param name="source">The source, as <c>neurail.source</c> names it.</param>
    /// <returns>The source, as <see cref="Source"/> holds it.</returns>
    public static string SourceOf(string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return Fold(ReferenceSyntax.Store.ReferencedNames(source) is [var store] ? ReferenceSyntax.Store.Reference(store) : source);
    }

    /// <summary>Whether two keys are, or can be, the same table: a workbook with no sheet named may be any of its sheets.</summary>
    /// <param name="other">The other key.</param>
    /// <returns><see langword="true"/> unless they are surely two tables.</returns>
    public bool MayBe(OntologyTableKey other) =>
        Source == other.Source && Table == other.Table && (Sheet == other.Sheet || Sheet is "" || other.Sheet is "");

    /// <summary>Finds, among many tables, those that are or can be the same as one.</summary>
    /// <param name="tables">The tables.</param>
    /// <returns>For a table, those of <paramref name="tables"/> it <see cref="MayBe"/>, each once.</returns>
    public static Func<OntologyTableKey, IEnumerable<OntologyTableKey>> Finder(IEnumerable<OntologyTableKey> tables)
    {
        var byFile = tables.Distinct().ToLookup(table => (table.Source, table.Table));
        var known = new Dictionary<OntologyTableKey, OntologyTableKey[]>();
        // Asked once per column, and a workbook can have hundreds of sheets with thousands of columns: worked out once.
        return table => known.TryGetValue(table, out var same) ? same : known[table] = [.. byFile[(table.Source, table.Table)].Where(table.MayBe)];
    }

    /// <summary>
    /// One way to write a name, so that names a source may take for the same are the same text. It also takes some
    /// different names for one, so it finds labels and never says that two names are surely the same.
    /// </summary>
    /// <param name="text">The name.</param>
    /// <returns>The name, trimmed and folded.</returns>
    public static string Fold(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        // Case goes first, so names a read takes for equal ignoring case are the same text from there on. Some file systems
        // and drives also take é written as one character or as two for the same name, and SQL Server full-width letters for
        // plain ones, so those are one here, though they can be two names elsewhere. Taking letters apart (FormKD) can leave
        // small ones, hence the case again. What can't be normalized is replaced: a lone surrogate (by EnumerateRunes) and U+FFFE.
        text = text.Trim().ToUpperInvariant();
        return Ascii.IsValid(text) ? text
            : string.Concat(text.EnumerateRunes()).Replace('\uFFFE', '\uFFFD').Normalize(NormalizationForm.FormKD).ToUpperInvariant();
    }

    // Trims spaces and some characters in any order: "/ /a.csv" is a.csv.
    private static string Trim(string text, params ReadOnlySpan<char> also)
    {
        var (start, end) = (0, text.Length);
        while (start < end && (char.IsWhiteSpace(text[start]) || also.Contains(text[start])))
        {
            start++;
        }

        while (end > start && (char.IsWhiteSpace(text[end - 1]) || also.Contains(text[end - 1])))
        {
            end--;
        }

        return text[start..end];
    }
}
