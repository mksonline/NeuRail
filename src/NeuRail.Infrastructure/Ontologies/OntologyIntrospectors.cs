using System.Globalization;
using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.References;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Credentials;
using NeuRail.Infrastructure.DocumentStores;
using NeuRail.Infrastructure.Parsers;
using NeuRail.Infrastructure.Tables;

namespace NeuRail.Infrastructure.Ontologies;

/// <summary>What an introspector found in one source, before it becomes a draft.</summary>
internal interface ISchemaReader
{
    /// <summary>Whether this reader handles the source.</summary>
    /// <param name="source">The source.</param>
    /// <returns><see langword="true"/> when it can read it.</returns>
    bool CanRead(OntologySource source);

    /// <summary>Reads the source's tables, columns and foreign keys.</summary>
    /// <param name="source">The source.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The tables and links.</returns>
    Task<(IReadOnlyList<DraftTable> Tables, IReadOnlyList<DraftLink> Links)> ReadAsync(OntologySource source, CancellationToken cancellationToken);
}

/// <summary>An introspector that drafts one source's ontology from what its <see cref="ISchemaReader"/> found.</summary>
internal abstract class SchemaIntrospector : IOntologyIntrospector, ISchemaReader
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

    /// <inheritdoc />
    public abstract bool CanRead(OntologySource source);

    /// <inheritdoc />
    public abstract Task<(IReadOnlyList<DraftTable> Tables, IReadOnlyList<DraftLink> Links)> ReadAsync(OntologySource source, CancellationToken cancellationToken);
}

/// <summary>
/// Reads a SQLite or SQL Server database credential's tables, columns, primary keys and foreign keys with fixed
/// statements of NeuRail's own (never user text) on the same read-only connection a Data Table read uses: SQLite's
/// <c>sqlite_master</c> with <c>pragma_table_info</c> and <c>pragma_foreign_key_list</c>; SQL Server's
/// <c>INFORMATION_SCHEMA</c> views only (DEC-075).
/// </summary>
/// <param name="tables">The Data Table source, which opens the connection.</param>
internal sealed class DatabaseOntologyIntrospector(DataTableSource tables) : SchemaIntrospector
{
    /// <summary>The most columns read from one source.</summary>
    public const int MaxRows = OntologyLimits.MaxSlots * 2;

    internal static readonly IReadOnlyList<string> SqliteStatements =
    [
        """
        SELECT m.name AS table_name, p.name AS column_name, p.type AS column_type, p.pk AS pk, p."notnull" AS not_null
        FROM sqlite_master AS m JOIN pragma_table_info(m.name) AS p
        WHERE m.type IN ('table', 'view') AND m.name NOT LIKE 'sqlite\_%' ESCAPE '\'
        ORDER BY m.name, p.cid
        """,
        """
        SELECT m.name AS table_name, f."from" AS column_name, f."table" AS target_table
        FROM sqlite_master AS m JOIN pragma_foreign_key_list(m.name) AS f
        WHERE m.type = 'table'
        ORDER BY m.name, f.id, f.seq
        """,
    ];

    internal static readonly IReadOnlyList<string> SqlServerStatements =
    [
        """
        SELECT c.TABLE_SCHEMA + '.' + c.TABLE_NAME AS table_name, c.COLUMN_NAME AS column_name, c.DATA_TYPE AS column_type,
            CASE WHEN k.COLUMN_NAME IS NULL THEN 0 ELSE 1 END AS pk, CASE WHEN c.IS_NULLABLE = 'NO' THEN 1 ELSE 0 END AS not_null
        FROM INFORMATION_SCHEMA.COLUMNS AS c
        LEFT JOIN (
            SELECT u.TABLE_SCHEMA, u.TABLE_NAME, u.COLUMN_NAME
            FROM INFORMATION_SCHEMA.TABLE_CONSTRAINTS AS t
            JOIN INFORMATION_SCHEMA.KEY_COLUMN_USAGE AS u ON u.CONSTRAINT_SCHEMA = t.CONSTRAINT_SCHEMA AND u.CONSTRAINT_NAME = t.CONSTRAINT_NAME
            WHERE t.CONSTRAINT_TYPE = 'PRIMARY KEY') AS k
            ON k.TABLE_SCHEMA = c.TABLE_SCHEMA AND k.TABLE_NAME = c.TABLE_NAME AND k.COLUMN_NAME = c.COLUMN_NAME
        ORDER BY c.TABLE_SCHEMA, c.TABLE_NAME, c.ORDINAL_POSITION
        """,
        """
        SELECT f.TABLE_SCHEMA + '.' + f.TABLE_NAME AS table_name, f.COLUMN_NAME AS column_name, p.TABLE_SCHEMA + '.' + p.TABLE_NAME AS target_table
        FROM INFORMATION_SCHEMA.REFERENTIAL_CONSTRAINTS AS r
        JOIN INFORMATION_SCHEMA.KEY_COLUMN_USAGE AS f ON f.CONSTRAINT_SCHEMA = r.CONSTRAINT_SCHEMA AND f.CONSTRAINT_NAME = r.CONSTRAINT_NAME
        JOIN INFORMATION_SCHEMA.KEY_COLUMN_USAGE AS p
            ON p.CONSTRAINT_SCHEMA = r.UNIQUE_CONSTRAINT_SCHEMA AND p.CONSTRAINT_NAME = r.UNIQUE_CONSTRAINT_NAME AND p.ORDINAL_POSITION = f.ORDINAL_POSITION
        ORDER BY f.TABLE_SCHEMA, f.TABLE_NAME, f.ORDINAL_POSITION
        """,
    ];

    /// <inheritdoc />
    public override bool CanRead(OntologySource source) => source?.Kind == OntologySourceKind.Database;

    /// <inheritdoc />
    public override async Task<(IReadOnlyList<DraftTable> Tables, IReadOnlyList<DraftLink> Links)> ReadAsync(OntologySource source, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        var (engine, results) = await tables.ReadFixedAsync(
            source.Name,
            engine => engine == DatabaseCredentialKind.SqlServer ? SqlServerStatements : SqliteStatements,
            MaxRows,
            cancellationToken).ConfigureAwait(false);
        return Read(engine, results[0], results[1]);
    }

    /// <summary>Turns the two schema results into tables and links.</summary>
    internal static (IReadOnlyList<DraftTable> Tables, IReadOnlyList<DraftLink> Links) Read(string engine, Table columns, Table keys)
    {
        var found = new List<DraftTable>();
        foreach (var group in Rows(columns).GroupBy(row => row["table_name"], StringComparer.Ordinal))
        {
            var rows = group.ToList();
            var primary = rows.Count(row => row["pk"] is not ("0" or ""));
            found.Add(new DraftTable(group.Key, [.. rows.Select(row => new DraftColumn(
                row["column_name"],
                Range(engine, row["column_type"]),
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

    /// <summary>The LinkML type for a declared column type; <see langword="null"/> for text.</summary>
    internal static string? Range(string engine, string declared)
    {
        var type = declared.ToUpperInvariant();
        if (engine == DatabaseCredentialKind.SqlServer)
        {
            return type switch
            {
                "BIT" => "boolean",
                "DATE" => "date",
                "DATETIME" or "DATETIME2" or "SMALLDATETIME" or "DATETIMEOFFSET" => "datetime",
                "TINYINT" or "SMALLINT" or "INT" or "BIGINT" => "integer",
                "DECIMAL" or "NUMERIC" or "MONEY" or "SMALLMONEY" => "decimal",
                "FLOAT" or "REAL" => "float",
                _ => null,
            };
        }

        return type switch
        {
            _ when type.Contains("BOOL", StringComparison.Ordinal) => "boolean",
            _ when type.Contains("DATETIME", StringComparison.Ordinal) || type.Contains("TIMESTAMP", StringComparison.Ordinal) => "datetime",
            _ when type.Contains("DATE", StringComparison.Ordinal) => "date",
            _ when type.Contains("CHAR", StringComparison.Ordinal) || type.Contains("CLOB", StringComparison.Ordinal) || type.Contains("TEXT", StringComparison.Ordinal) => null,
            _ when type.Contains("INT", StringComparison.Ordinal) => "integer",
            _ when type.Contains("REAL", StringComparison.Ordinal) || type.Contains("FLOA", StringComparison.Ordinal) || type.Contains("DOUB", StringComparison.Ordinal) => "float",
            _ when type.Contains("DEC", StringComparison.Ordinal) || type.Contains("NUM", StringComparison.Ordinal) => "decimal",
            _ => null,
        };
    }
}

/// <summary>
/// Reads a CSV or Excel file in a document store: one thing per file (CSV) or per visible sheet (Excel), with the
/// header row's names as details, typed from the first rows. Files have no keys, so nothing is an identifier or a link.
/// </summary>
/// <param name="files">Reads store files, up to the store file limit.</param>
/// <param name="stores">The workspace's document stores, for Excel files.</param>
internal sealed class FileOntologyIntrospector(StoreFileReader files, IDocumentStores stores) : SchemaIntrospector
{
    /// <summary>The rows read to type the columns.</summary>
    public const int SampleRows = 200;

    private static readonly string[] Extensions = [".csv", ".tsv", ".xlsx"];

    /// <inheritdoc />
    public override bool CanRead(OntologySource source) =>
        source?.Kind == OntologySourceKind.File && source.Path is { } path && Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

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

        if (string.Equals(Path.GetExtension(path), ".xlsx", StringComparison.OrdinalIgnoreCase))
        {
            await using var content = await stores.OpenReadAsync(store, path, cancellationToken).ConfigureAwait(false);
            var sheets = await SpreadsheetDocumentParser.SheetsAsync(content, path, SampleRows + 1, cancellationToken).ConfigureAwait(false);
            return ([.. sheets.Where(sheet => sheet.Rows.Count > 0).Select(sheet => Draft($"{path}#{sheet.Sheet}", sheet.Rows))], []);
        }

        var raw = await files.ReadTextAsync(store, path, cancellationToken).ConfigureAwait(false);
        var separator = string.Equals(Path.GetExtension(path), ".tsv", StringComparison.OrdinalIgnoreCase) ? '\t' : CsvDocumentParser.DetectSeparator(raw);
        var rows = CsvDocumentParser.Parse(raw, separator, ParserLimits.MaxCharacters, SampleRows + 1);
        return (rows.Count == 0 ? [] : [Draft(path, rows)], []);
    }

    // Types the columns the way a Data Table read will, so the draft's ranges match what Calculate sees.
    private static DraftTable Draft(string table, List<IReadOnlyList<string>> rows)
    {
        var typed = TableBuilder.Build(table, rows[0], [], [.. rows.Skip(1).Select(row => row.Cast<object?>().ToArray())], false);
        return new DraftTable(table, [.. typed.Columns.Select(column => new DraftColumn(column.Name, column.Type switch
        {
            ColumnType.Number => "decimal",
            ColumnType.Date => "date",
            ColumnType.YesNo => "boolean",
            _ => null,
        }))]);
    }
}
