using System.Data.Common;
using System.Diagnostics;
using System.Globalization;
using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.References;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Credentials;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Descriptions;
using NeuRail.Infrastructure.DocumentStores;
using NeuRail.Infrastructure.Ontologies;
using NeuRail.Infrastructure.Tables.Engines;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace NeuRail.Infrastructure.Tables;

/// <summary>
/// Reads tables for the Data Table widget (R2.10) from the current workspace: a CSV file, an Excel sheet or a folder's files in a document
/// store (<see cref="TableFileReader"/>), or a database through a database credential, whose engine opens it (<see cref="DatabaseEngine"/>, DEC-128). Every statement
/// passes <see cref="QueryGuard"/> in its engine's dialect first, at this one place, and its parameters are bound, never
/// pasted into the text. Then the connection itself is read-only. Reads stop at the row cap and the time limit.
/// </summary>
/// <param name="db">The workspace-scoped database.</param>
/// <param name="kinds">The credential kinds.</param>
/// <param name="vault">Decrypts credential secrets.</param>
/// <param name="files">Reads store files, up to the store file limit, for an engine whose database is one.</param>
/// <param name="tableFiles">Reads CSV files and Excel sheets.</param>
/// <param name="ontologies">The workspace's ontologies, for a read that must stay inside one.</param>
/// <param name="describer">Describes what is read, and knows the tags of every earlier read.</param>
/// <param name="logger">The logger: ids and counts only.</param>
internal sealed partial class DataTableSource(
    NeuRailDbContext db,
    CredentialKindRegistry kinds,
    CredentialVault vault,
    StoreFileReader files,
    TableFileReader tableFiles,
    IOntologies ontologies,
    TableDescriber describer,
    ILogger<DataTableSource> logger) : IDataTableSource
{
    // Far more columns than one ontology holds, so that a table far down a big catalog is still found.
    private const int MaxCatalogRows = 50_000;

    // Past its cap a read counts the rows it leaves (R9.3), up to this many and for this long: a cut of a huge table is
    // then said without a total, and the count never makes a read that was in time late.
    private const long MaxCountedRows = 1_000_000;
    private static readonly TimeSpan MaxCountTime = TimeSpan.FromSeconds(2);

    /// <inheritdoc />
    public async Task<Table> ReadAsync(DataTableQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.Thing is not null && (string.IsNullOrWhiteSpace(query.Ontology) || !string.IsNullOrWhiteSpace(query.Sql)))
        {
            throw new WidgetException("A read for one thing needs an ontology and a whole table or file, not a SELECT.", "Name the ontology and the table, or leave out the thing.");
        }

        var maxRows = Math.Clamp(query.MaxRows, 1, TableLimits.MaxRows);
        var timeout = query.Timeout <= TimeSpan.Zero || query.Timeout > TimeSpan.FromMinutes(5) ? TimeSpan.FromSeconds(30) : query.Timeout;
        using var limit = new CancellationTokenSource(timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit.Token);
        TableRead read;
        OpenDatabase? database = null;
        try
        {
            (read, database) = query.Connection.IsEmpty
                ? (await ReadFileAsync(query, maxRows, linked.Token).ConfigureAwait(false), null)
                : await ReadDatabaseAsync(query, maxRows, timeout, linked.Token).ConfigureAwait(false);
            Log.Read(logger, read.Table.Rows.Count, read.Table.Columns.Count, read.Table.Truncated);
        }
        catch (OperationCanceledException) when (limit.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new WidgetException($"Reading the table took longer than {timeout.TotalSeconds:0} seconds.", "Read fewer rows, add a WHERE, or allow more time in the widget.");
        }

        var (shared, lowered) = db.CurrentWorkspaceId is { } workspace
            ? await describer.ShareAsync(workspace, query, read, token => LookAsync(read, database, token), cancellationToken).ConfigureAwait(false)
            : (SharedTags.None, LoweredResult.None);
        if (Reminder(lowered) is { } reminder)
        {
            query.Report?.Invoke(reminder);
        }

        return TableLabels.Apply(query, read, shared, lowered.Shown);
    }

    // The source's structure: its catalog, or the first rows of the file read.
    private async Task<SourceLooks> LookAsync(TableRead read, OpenDatabase? database, CancellationToken cancellationToken)
    {
        if (database is null)
        {
            var look = await LookAsync(read.Source, read.Named!, cancellationToken).ConfigureAwait(false);
            return new SourceLooks([look], IsCut: false, await PlaceOfStoreAsync(ReferenceSyntax.Store.ReferencedNames(read.Source)[0], cancellationToken).ConfigureAwait(false));
        }

        var (structures, isCut) = await StructuresAsync(database, cancellationToken).ConfigureAwait(false);
        return new SourceLooks([.. structures.Select(each => new SourceLook(each, null))], isCut, await PlaceOfAsync(database, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>Where a source is: its server and database, or its folder, as a hash (<see cref="SourcePlace"/>).</summary>
    /// <param name="source">The database credential's name, or the store's reference.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>The place.</returns>
    internal async Task<string> PlaceOfAsync(string source, CancellationToken cancellationToken) =>
        ReferenceSyntax.Store.HasReferences(source)
            ? await PlaceOfStoreAsync(ReferenceSyntax.Store.ReferencedNames(source)[0], cancellationToken).ConfigureAwait(false)
            : await PlaceOfAsync(await OpenAsync(source, "Pick another database credential.", cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);

    private async Task<string> PlaceOfAsync(OpenDatabase database, CancellationToken cancellationToken)
    {
        var (_, engine, values) = database;
        var store = engine.StoreName(values) is { } name ? await PlaceOfStoreAsync(name, cancellationToken).ConfigureAwait(false) : null;
        return SourcePlace.Hash([engine.Id, store, .. engine.PlaceOf(values)]);
    }

    private async Task<string> PlaceOfStoreAsync(string name, CancellationToken cancellationToken) =>
        await db.DocumentStores.AsNoTracking().FirstOrDefaultAsync(store => store.Name == name, cancellationToken).ConfigureAwait(false) is { } store ? SourcePlace.Of(store) : string.Empty;

    // The edits hold whatever changed; the run only says that someone should look at them again, until someone did.
    private static ValidationIssue? Reminder(LoweredResult lowered)
    {
        const string Advice = "Press Ontology on a Data Table that reads it to look through it. Save or accept it there and this reminder stops.";
        if (lowered.Due is [var (table, review), ..])
        {
            var marks = review.Marks.Take(5).Select(mark => mark.IsGone ? $"{mark.Column} is gone" : $"{mark.Column} was {mark.WasWords} and is {mark.NowWords}");
            var what = string.Join(", ", (review.Moved ? ["it is read from another place"] : Array.Empty<string>()).Concat(marks));
            return ValidationIssue.Warning(IssueCodes.SourceChangedSinceReview, $"{table} changed since you last looked at its ontology: {what}. Your changes to it still count.", Advice);
        }

        return lowered.Unknown.Count == 0 ? null : ValidationIssue.Info(
            IssueCodes.SourceChangedSinceReview,
            $"NeuRail couldn't tell whether {string.Join(", ", lowered.Unknown)} {(lowered.Unknown.Count == 1 ? "is the column" : "are the columns")} you allowed to show, so {(lowered.Unknown.Count == 1 ? "it stays" : "they stay")} masked.",
            "Write the table's or file's name just as its source does, with its schema.");
    }

    /// <summary>Looks at a file or a sheet: its columns, typed by its first rows.</summary>
    /// <param name="source">The store's reference.</param>
    /// <param name="name">The file's path, with its sheet for a workbook.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The structure and the rows looked at.</returns>
    /// <exception cref="WidgetException">The file can't be read as a table.</exception>
    internal async Task<SourceLook> LookAsync(string source, string name, CancellationToken cancellationToken)
    {
        var (path, sheet) = SheetPath.Split(name);
        var (store, file) = TableFileReader.Locate(source, path);
        var sample = await tableFiles.ReadAsync(store, file, sheet, FileOntologyIntrospector.SampleRows, cancellationToken).ConfigureAwait(false);
        if (sample.Problem is { } problem)
        {
            throw new WidgetException(problem, TableFileReader.HeaderAdvice);
        }

        var table = sample.ToTable();
        return new SourceLook(SourceStructure.OfRows(ReferenceSyntax.Store.Reference(store), sample.Key, table), table);
    }

    /// <summary>The tokens of a query in a database's own language. The query isn't checked and never runs.</summary>
    /// <param name="credential">The database credential's name.</param>
    /// <param name="query">The query as written, with its fills.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>The tokens.</returns>
    /// <exception cref="WidgetException">The credential doesn't exist or isn't a database.</exception>
    internal async Task<IReadOnlyList<QueryToken>> TokensAsync(string credential, string query, CancellationToken cancellationToken)
    {
        var (name, engine, _) = await OpenAsync(credential, "Create a database credential under Credentials, or pick another one in the widget.", cancellationToken).ConfigureAwait(false);
        var filled = QueryTemplate.Parameterize(query);
        return DialectOf(engine, name).Analyze(filled.Problem is null ? filled.Text : query).Tokens;
    }

    /// <summary>The structure of every table and view of a database, from its catalog.</summary>
    /// <param name="credential">The database credential's name.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The structures, and whether the database has more than are read.</returns>
    /// <exception cref="WidgetException">The credential doesn't exist, isn't a database, or a statement failed.</exception>
    internal async Task<(IReadOnlyList<SourceStructure> Structures, bool IsCut)> StructuresAsync(string credential, CancellationToken cancellationToken)
    {
        return await StructuresAsync(await OpenAsync(credential, "Create a database credential under Credentials, or pick another one.", cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
    }

    private async Task<(IReadOnlyList<SourceStructure> Structures, bool IsCut)> StructuresAsync(OpenDatabase database, CancellationToken cancellationToken)
    {
        var (engine, columns, links) = await ReadSchemaAsync(database, MaxCatalogRows, cancellationToken).ConfigureAwait(false);
        var structures = SourceStructure.OfDatabase(database.Name, engine, columns, links);

        // The last table of a cut catalog may miss columns: better not known than described wrongly.
        return (columns.Truncated ? [.. structures.SkipLast(1)] : structures, columns.Truncated);
    }

    // A workbook read with no sheet named still has one: its key says which was read.
    private async Task<TableRead> ReadFileAsync(DataTableQuery query, int maxRows, CancellationToken cancellationToken)
    {
        var (store, path) = TableFileReader.Locate(query.Store, query.Path);
        var laid = await OntologyAsync(query, cancellationToken).ConfigureAwait(false);
        var ontology = laid?.Laid;

        // A thing made from a column is its values: they are looked for in as many rows as a read may take, then capped.
        var isDistinct = query.Thing is { } thing && ontology?.ValuesOf(thing) is not null;
        var file = await tableFiles.ReadAsync(store, path, query.Sheet, isDistinct ? TableLimits.MaxRows : maxRows, cancellationToken).ConfigureAwait(false);

        // Before anything is said about its columns or cells, the ontology must allow the sheet.
        var table = ontology is null
            ? file.ToTable(query.Name)
            : ConfirmedOnly(query, new OntologyQueryRule(ontology, ReferenceSyntax.Store.Reference(store)), file.Key, file.ToTable(query.Name));
        // A file cut before its values were told apart has an unknown number of them.
        table = isDistinct ? DistinctValues(table, maxRows, null) : table;
        if (file.Problem is { } problem)
        {
            throw new WidgetException(problem, TableFileReader.HeaderAdvice);
        }

        if (file.UnreadCount > 0)
        {
            query.Report?.Invoke(ValidationIssue.Warning(
                IssueCodes.CellsWithoutValue,
                $"{file.UnreadCount} {(file.UnreadCount == 1 ? "cell" : "cells")} of the sheet \"{TableFileReader.Shown(file.Name)}\" of \"{path}\" {(file.UnreadCount == 1 ? "was" : "were")} read as empty: "
                    + $"{string.Join(", ", file.Unread)}{(file.UnreadCount > file.Unread.Count ? ", …" : string.Empty)}. Each holds an error or a formula with no saved value.",
                "Open the workbook in Excel, fix the cells that show an error, and save it so its formulas have values."));
        }

        var source = ReferenceSyntax.Store.Reference(store);
        return MapLowerings.Read(table, source, file.Key, null, laid);
    }

    // A file read under an ontology keeps only what it confirmed, as a database read selects only confirmed columns:
    // the file or sheet must be a confirmed thing of the store, and its draft or unknown columns are dropped.
    private static Table ConfirmedOnly(DataTableQuery query, OntologyQueryRule rule, string key, Table table)
    {
        var columns = (query.Thing is { } thing ? rule.ReadOf(key, thing)?.Columns : rule.ConfirmedColumns(key)) is { Count: > 0 } confirmed
            ? confirmed
            : throw new WidgetException($"{Named(query, key)} isn't a confirmed thing of the ontology {query.Ontology}, or has no confirmed details.", "Confirm the thing and its details on the Data Map or the Ontologies page first; drafts can't be read.");
        var kept = table.Columns.Select((column, index) => (column, index)).Where(each => columns.Contains(each.column.Name, StringComparer.OrdinalIgnoreCase)).ToList();
        return table.With([.. kept.Select(each => each.column)], [.. table.Rows.Select(row => kept.Select(each => row[each.index]).ToArray())]);
    }

    private static string Named(DataTableQuery query, string table) => query.Thing is { } thing ? $"{thing} on {table}" : table;

    // Each non-empty value once, in the order read. Blank text is left out here, not in SQL, where <> '' also drops the
    // number 0 on some engines.
    private static Table DistinctValues(Table table, int maxRows, long? counted)
    {
        var seen = new HashSet<object>();
        var rows = table.Rows.Where(row => row is [{ } value] && !(value is string text && string.IsNullOrWhiteSpace(text)) && seen.Add(value)).ToList();
        return new Table(table.Name, table.Columns, rows.Count > maxRows ? [.. rows.Take(maxRows)] : rows, table.Sources)
        {
            Truncated = table.Truncated || rows.Count > maxRows,
            TotalRows = table.Truncated ? counted : rows.Count > maxRows ? rows.Count : null,
        };
    }

    private async Task<(TableRead Read, OpenDatabase Database)> ReadDatabaseAsync(DataTableQuery query, int maxRows, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var database = await OpenAsync(
            query.Connection.Name ?? string.Empty, "Create a database credential under Credentials, or pick another one in the widget.", cancellationToken).ConfigureAwait(false);
        var (name, engine, values) = database;
        var laid = await OntologyAsync(query, cancellationToken).ConfigureAwait(false);
        var ontology = laid?.Laid;
        var rule = ontology is null ? null : new OntologyQueryRule(ontology, name);
        var sql = Statement(query, engine, rule);
        // Every statement passes QueryGuard in its engine's dialect; an engine without one reads nothing (fail closed).
        var dialect = DialectOf(engine, name);
        var options = new QueryGuardOptions { RowsCapped = true, Rules = rule is null ? [] : [rule] };
        if (QueryGuard.Check(sql, dialect, options).FirstOrDefault(issue => issue.Severity == IssueSeverity.Error) is { } refused)
        {
            throw new WidgetException($"{refused.Code}: {refused.Message}", refused.Recommendation);
        }

        var tokens = !string.IsNullOrWhiteSpace(query.Sql) ? dialect.Analyze(sql).Tokens : null;
        var table = await engine.ReadAsync(values, sql, timeout, files, async command =>
        {
            command.CommandText = sql;
            Bind(command, query.Parameters);
            if (rule is not null && engine.FirstUnconfirmed(command, rule, cancellationToken) is { } unconfirmed)
            {
                throw Unconfirmed(engine, unconfirmed, sql, query.Ontology!);
            }

            return await ReadAsync(command, engine, query.Name ?? query.Table ?? "Query", maxRows, cancellationToken, count: true).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
        table = query.Thing is { } thing && ontology?.ValuesOf(thing) is not null ? DistinctValues(table, maxRows, table.TotalRows) : table;
        return (MapLowerings.Read(table, name, query.Table, tokens, laid), database);
    }

    // The second wall (DEC-131) refused what QueryGuard let through: a gap in the check, so the log says so, without the
    // query. The run names the table or column only when the query wrote it.
    private WidgetException Unconfirmed(DatabaseEngine engine, string name, string sql, string ontology)
    {
        Log.SecondWall(logger, engine.Id);
        var what = name.Split('.').All(part => sql.Contains(part, StringComparison.OrdinalIgnoreCase)) ? name : "a table or column";
        return new WidgetException(
            $"{IssueCodes.QueryOutsideOntology}: {engine.Name} would read {what} for this query, which isn't confirmed in the ontology {ontology}.",
            "Write a plain SELECT on confirmed things and their confirmed details, or confirm this one first.");
    }

    // The ontology a read must stay inside; null when it names none.
    private async Task<LaidOntology?> OntologyAsync(DataTableQuery query, CancellationToken cancellationToken) =>
        string.IsNullOrWhiteSpace(query.Ontology)
            ? null
            : await ReadOntologyAsync(query.Ontology, cancellationToken).ConfigureAwait(false)
                ?? throw new WidgetException($"This workspace has no ontology named \"{query.Ontology}\".", "Add it on the Ontologies page, or clear the widget's ontology.");

    // Ontologies that come from elsewhere say everything themselves.
    private async Task<LaidOntology?> ReadOntologyAsync(string name, CancellationToken cancellationToken) =>
        ontologies is WorkspaceOntologies own ? await own.ReadAsync(name, cancellationToken).ConfigureAwait(false)
            : await ontologies.FindAsync(name, cancellationToken).ConfigureAwait(false) is { } document ? new LaidOntology(document, document) : null;

    /// <summary>
    /// The statement to run: the query's SELECT, or a SELECT of its table's columns: every column, or with an ontology,
    /// only the columns it has confirmed, or those of the one thing the read is for.
    /// </summary>
    internal static string Statement(DataTableQuery query, DatabaseEngine engine, OntologyQueryRule? rule = null)
    {
        if (!string.IsNullOrWhiteSpace(query.Sql))
        {
            return string.IsNullOrWhiteSpace(query.Table)
                ? query.Sql
                : throw new WidgetException("Give a table or a SELECT, not both.", "Clear the table name, or clear the SELECT.");
        }

        var table = query.Table?.Trim() ?? string.Empty;
        var parts = table.Split('.');
        if (table.Length == 0 || parts.Length > 2 || !parts.All(IsSafeName))
        {
            throw new WidgetException("Give a table name, such as Invoices or dbo.Invoices, or write a SELECT.", "Table names can't hold quotes, brackets or ;.");
        }

        var from = " FROM " + string.Join('.', parts.Select(engine.Quote));
        if (rule is null)
        {
            return "SELECT *" + from;
        }

        // With an ontology, the table must be a confirmed thing, and only its confirmed columns are read; the guard
        // still checks the statement built here.
        var read = query.Thing is { } thing ? rule.ReadOf(table, thing) : new OntologyThingRead(rule.ConfirmedColumns(table) ?? [], false);
        var columns = read is { Columns: { Count: > 0 } confirmed }
            ? confirmed
            : throw new WidgetException($"{Named(query, table)} isn't a confirmed thing of the ontology {query.Ontology}, or has no confirmed details.", "Confirm the thing and its details on the Ontologies page first; drafts can't be read.");
        if (!columns.All(IsSafeName))
        {
            throw new WidgetException($"The ontology {query.Ontology} names a column of {table} that can't be read safely.", "Column names can't hold quotes, brackets or ;. Fix the column on the Ontologies page.");
        }

        return read.Distinct
            ? $"SELECT DISTINCT {engine.Quote(columns[0])}{from} WHERE {engine.Quote(columns[0])} IS NOT NULL"
            : "SELECT " + string.Join(", ", columns.Select(engine.Quote)) + from;
    }

    // A name an engine can quote as it is: nothing in it ends the quotes of any engine.
    private static bool IsSafeName(string name) => name.Length is > 0 and <= 128 && !name.Any(c => char.IsControl(c) || c is '"' or '[' or ']' or '`' or ';');

    /// <summary>
    /// Reads a database credential's structure with its engine's fixed statements (the ontology introspector's, never user
    /// text), on the same read-only connection a read uses.
    /// </summary>
    /// <param name="credential">The database credential's name.</param>
    /// <param name="maxRows">The most rows per statement.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    /// <returns>The engine, its columns and its foreign keys, as <see cref="DatabaseSchemaQueries"/> names them.</returns>
    /// <exception cref="WidgetException">The credential doesn't exist, isn't a database, or a statement failed.</exception>
    internal async Task<(DatabaseEngine Engine, Table Columns, Table Links)> ReadSchemaAsync(string credential, int maxRows, CancellationToken cancellationToken) =>
        await ReadSchemaAsync(await OpenAsync(credential, "Create a database credential under Credentials, or pick another one.", cancellationToken).ConfigureAwait(false), maxRows, cancellationToken).ConfigureAwait(false);

    private async Task<(DatabaseEngine Engine, Table Columns, Table Links)> ReadSchemaAsync(OpenDatabase database, int maxRows, CancellationToken cancellationToken)
    {
        var (name, engine, values) = database;
        _ = DialectOf(engine, name);
        var timeout = TimeSpan.FromSeconds(30);
        using var limit = new CancellationTokenSource(timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit.Token);
        var token = linked.Token;
        return await engine.ReadAsync(values, null, timeout, files, async command =>
        {
            command.CommandText = engine.Schema.Columns;
            var columns = await ReadAsync(command, engine, "Schema", maxRows, token).ConfigureAwait(false);
            command.CommandText = engine.Schema.Links;
            return (engine, columns, await ReadAsync(command, engine, "Schema", maxRows, token).ConfigureAwait(false));
        }, token).ConfigureAwait(false);
    }

    // A database credential of the workspace, with its engine. An engine this server doesn't know reads nothing.
    private async Task<OpenDatabase> OpenAsync(string name, string advice, CancellationToken cancellationToken)
    {
        const string NotADatabase = "Pick a credential of the kind Database, or create one under Credentials.";
        var row = await db.Credentials.AsNoTracking().FirstOrDefaultAsync(credential => credential.Name == name, cancellationToken).ConfigureAwait(false);
        if (row is null)
        {
            // A model's connection is an assistant (DEC-171): naming one here is a wrong pick, not a missing row.
            throw await db.Assistants.AsNoTracking().AnyAsync(assistant => assistant.Name == name, cancellationToken).ConfigureAwait(false)
                ? new WidgetException($"\"{name}\" isn't a database credential.", NotADatabase)
                : new WidgetException($"This workspace has no credential named \"{name}\".", advice);
        }

        var (kind, values) = CredentialRows.Open(row, kinds, vault);
        if (kind is not DatabaseCredentialKind databases)
        {
            throw new WidgetException($"\"{name}\" isn't a database credential.", NotADatabase);
        }

        return new OpenDatabase(row.Name, databases.EngineOf(values) ?? throw NoEngine(name, databases), values);
    }

    private sealed record OpenDatabase(string Name, DatabaseEngine Engine, CredentialValues Values);

    private static IQueryDialect DialectOf(DatabaseEngine engine, string credential) => engine.Dialect
        ?? throw new WidgetException($"This server can't check queries for {engine.Name}, so it reads nothing from \"{credential}\".", "Ask whoever runs this NeuRail server to add the engine's query dialect.");

    private static WidgetException NoEngine(string name, DatabaseCredentialKind databases) =>
        new($"The credential \"{name}\" has no engine NeuRail knows.", $"Set its engine to {databases.Choices} on the Credentials page.");

    private static async Task<Table> ReadAsync(DbCommand command, DatabaseEngine engine, string name, int maxRows, CancellationToken cancellationToken, bool count = false)
    {
        // Sequential access lets a long value be read in part, so a huge cell never sits in memory whole.
        await using var reader = await command.ExecuteReaderAsync(System.Data.CommandBehavior.SingleResult | System.Data.CommandBehavior.SequentialAccess, cancellationToken).ConfigureAwait(false);
        var names = Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).Cast<string?>().ToList();
        var hints = Enumerable.Range(0, reader.FieldCount).Select(i => engine.ColumnTypeOf(reader.GetDataTypeName(i) ?? string.Empty)).ToList();
        var rows = new List<object?[]>();
        var truncated = false;
        long? total = null;
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (rows.Count == maxRows)
            {
                truncated = true;
                total = count ? await CountRestAsync(reader, maxRows, cancellationToken).ConfigureAwait(false) : null;
                break;
            }

            var cells = new object?[reader.FieldCount];
            for (var i = 0; i < cells.Length; i++)
            {
                cells[i] = await reader.IsDBNullAsync(i, cancellationToken).ConfigureAwait(false) ? null : Cell(engine, reader, i);
            }

            rows.Add(cells);
        }

        return TableBuilder.Build(name, names, hints, rows, truncated, total);
    }

    // The reader stands on the first row past the cap: that row and those after it are counted and none is read, so no
    // statement is sent that the checks didn't see. Null when the count was given up.
    private static async Task<long?> CountRestAsync(DbDataReader reader, int read, CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        long total = read + 1;
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (++total > MaxCountedRows || Stopwatch.GetElapsedTime(started) > MaxCountTime)
            {
                return null;
            }
        }

        return total;
    }

    // A cell, with text cut one character past the cell limit (TableBuilder adds the ellipsis) and binary data named,
    // not read.
    private static object? Cell(DatabaseEngine engine, DbDataReader reader, int ordinal)
    {
        var type = reader.GetFieldType(ordinal);
        return type == typeof(byte[]) ? "(binary data)"
            : type == typeof(string) ? engine.ReadText(reader, ordinal, TableLimits.MaxCellLength + 1)
            : reader.GetValue(ordinal);
    }

    internal static void Bind(DbCommand command, IReadOnlyDictionary<string, object?> parameters)
    {
        foreach (var (key, value) in parameters)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = key.StartsWith('@') ? key : "@" + key;
            parameter.Value = value switch
            {
                null => DBNull.Value,
                DateTimeOffset date => date.UtcDateTime,
                string or decimal or bool => value,
                _ => Convert.ToString(value, CultureInfo.InvariantCulture),
            };
            command.Parameters.Add(parameter);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Data Table read {Rows} rows of {Columns} columns (truncated: {Truncated})")]
        public static partial void Read(ILogger logger, int rows, int columns, bool truncated);

        [LoggerMessage(EventId = 3102, Level = LogLevel.Warning, Message = "The {Engine} engine refused a query under an ontology that QueryGuard had let through")]
        public static partial void SecondWall(ILogger logger, string engine);
    }
}
