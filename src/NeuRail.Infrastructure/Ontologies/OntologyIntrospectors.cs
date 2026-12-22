using System.Globalization;
using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.References;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Tables;
using NeuRail.Infrastructure.Tables.Engines;

namespace NeuRail.Infrastructure.Ontologies;

/// <summary>An introspector that drafts one source's ontology from the tables, columns and links it reads.</summary>
internal abstract class SchemaIntrospector : IOntologyIntrospector
{
    /// <inheritdoc />
    public bool CanDraft(OntologySource source) => CanRead(source);

    /// <inheritdoc />
    public async Task<OntologyDocument> DraftAsync(OntologySource source, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        var (tables, links) = await ReadAsync(source, cancellationToken).ConfigureAwait(false);
        var builder = new OntologyDraftBuilder();
        builder.Add(source.Name, tables, links);
        return builder.Build(source.Name.TrimStart('$').Replace(':', '-'));
    }

    /// <summary>Whether this introspector reads the source.</summary>
    /// <param name="source">The source.</param>
    /// <returns><see langword="true"/> when it can read it.</returns>
    public abstract bool CanRead(OntologySource source);

    /// <summary>Reads the source's tables, columns and foreign keys.</summary>
    /// <param name="source">The source.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The tables and links.</returns>
    public abstract Task<(IReadOnlyList<DraftTable> Tables, IReadOnlyList<DraftLink> Links)> ReadAsync(OntologySource source, CancellationToken cancellationToken);
}

/// <summary>
/// Reads a database credential's tables, columns, primary keys and foreign keys with its engine's fixed statements
/// (<see cref="DatabaseSchemaQueries"/>, never user text) on the same read-only connection a Data Table read uses.
/// </summary>
/// <param name="tables">The Data Table source, which opens the connection.</param>
internal sealed class DatabaseOntologyIntrospector(DataTableSource tables) : SchemaIntrospector
{
    /// <summary>The most columns read from one source.</summary>
    public const int MaxRows = OntologyLimits.MaxSlots * 2;

    /// <inheritdoc />
    public override bool CanRead(OntologySource source) => source?.Kind == OntologySourceKind.Database;

    /// <inheritdoc />
    public override async Task<(IReadOnlyList<DraftTable> Tables, IReadOnlyList<DraftLink> Links)> ReadAsync(OntologySource source, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        var (engine, columns, links) = await tables.ReadSchemaAsync(source.Name, MaxRows, cancellationToken).ConfigureAwait(false);
        return Read(engine, columns, links);
    }

    /// <summary>Turns the two schema results into tables and links.</summary>
    internal static (IReadOnlyList<DraftTable> Tables, IReadOnlyList<DraftLink> Links) Read(DatabaseEngine engine, Table columns, Table keys)
    {
        var found = new List<DraftTable>();
        foreach (var group in Rows(columns).GroupBy(row => row["table_name"], StringComparer.Ordinal))
        {
            var rows = group.ToList();
            var primary = rows.Count(row => row["pk"] is not ("0" or ""));
            found.Add(new DraftTable(group.Key, [.. rows.Select(row => new DraftColumn(
                row["column_name"],
                engine.RangeOf(row["column_type"]),
                Identifier: primary == 1 && row["pk"] is not ("0" or ""),
                Required: row["not_null"] is "1" or "True" or "true"))]));
        }

        var links = Rows(keys)
            .Select(row => new DraftLink(row["table_name"], row["column_name"], row["target_table"]))
            .ToList();
        return (found, links);
    }

    private static IEnumerable<Dictionary<string, string>> Rows(Table table) =>
        table.Rows.Select(row => table.Columns.Select((column, i) => (column.Name, Value: Convert.ToString(row[i], CultureInfo.InvariantCulture) ?? string.Empty))
            .ToDictionary(cell => cell.Name, cell => cell.Value, StringComparer.OrdinalIgnoreCase));
}

/// <summary>
/// Reads a CSV or Excel file in a document store: one thing per file (CSV) or per sheet (Excel), with the
/// header row's names as details, typed from the first rows. Files have no keys, so nothing is an identifier or a link.
/// </summary>
/// <param name="files">Reads the files, as Data Table does.</param>
internal sealed class FileOntologyIntrospector(TableFileReader files) : SchemaIntrospector
{
    /// <summary>The rows read to type the columns.</summary>
    public const int SampleRows = 200;

    /// <inheritdoc />
    public override bool CanRead(OntologySource source) =>
        source?.Kind == OntologySourceKind.File && TableFiles.CanRead(source.Path);

    /// <summary>How long one file may take to read, as a database read.</summary>
    public static readonly TimeSpan ReadLimit = TimeSpan.FromSeconds(30);

    /// <inheritdoc />
    public override async Task<(IReadOnlyList<DraftTable> Tables, IReadOnlyList<DraftLink> Links)> ReadAsync(OntologySource source, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(ReadLimit);
        try
        {
            return await ReadFileAsync(source, limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new WidgetException($"Reading {source.Path} took longer than {ReadLimit.TotalSeconds:0} seconds.", "Use a smaller file, or a sheet with fewer columns.");
        }
    }

    private async Task<(IReadOnlyList<DraftTable> Tables, IReadOnlyList<DraftLink> Links)> ReadFileAsync(OntologySource source, CancellationToken cancellationToken)
    {
        var store = ReferenceSyntax.Store.HasReferences(source.Name) ? ReferenceSyntax.Store.ReferencedNames(source.Name).FirstOrDefault() : source.Name;
        var path = (source.Path ?? string.Empty).Trim().Replace('\\', '/').Trim('/');
        if (string.IsNullOrEmpty(store) || !CanRead(source with { Path = path }))
        {
            throw new WidgetException("Give a store and a CSV or Excel file in it.", "Pick a .csv, .tsv or .xlsx file.");
        }

        var read = await files.ReadAllAsync(store, path, SampleRows, cancellationToken).ConfigureAwait(false);
        return ([.. read.Select(Draft)], []);
    }

    // Types the columns the way a Data Table read will, so the draft's ranges match what Calculate sees.
    private static DraftTable Draft(TableFile file) =>
        new(file.Key, [.. file.ToTable().Columns.Select(column => new DraftColumn(column.Name, column.Type switch
        {
            ColumnType.Number => "decimal",
            ColumnType.Date => "date",
            ColumnType.YesNo => "boolean",
            _ => null,
        }))]);
}
