using System.Data.Common;
using System.Globalization;
using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.References;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Credentials;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.DocumentStores;
using NeuRail.Infrastructure.Network;
using NeuRail.Infrastructure.Parsers;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace NeuRail.Infrastructure.Tables;

/// <summary>
/// Reads tables for the Data Table widget (R2.10) from the current workspace: a CSV file in a document store, a SQLite
/// file in a document store (through a database credential), or a SQL Server (through a database credential). Every
/// statement passes <see cref="QueryGuard"/> in its engine's dialect first, at this one place, and its parameters are
/// bound, never pasted into the text. Then the connection itself is read-only: SQLite
/// opens a private copy of the file in read-only mode with <c>query_only</c> and an untrusted schema; SQL Server reads in
/// a transaction that is always rolled back. Reads stop at the row cap and the time limit.
/// </summary>
/// <param name="db">The workspace-scoped database.</param>
/// <param name="kinds">The credential kinds.</param>
/// <param name="vault">Decrypts credential secrets.</param>
/// <param name="files">Reads store files, up to the store file limit, which also caps a SQLite or CSV file.</param>
/// <param name="guard">Checks SQL Server addresses.</param>
/// <param name="dialects">QueryGuard's dialects, one per database engine.</param>
/// <param name="storage">The data directory, which holds the private copies of SQLite files.</param>
/// <param name="ontologies">The workspace's ontologies, for a read that must stay inside one.</param>
/// <param name="logger">The logger: ids and counts only.</param>
internal sealed partial class DataTableSource(
    NeuRailDbContext db,
    CredentialKindRegistry kinds,
    CredentialVault vault,
    StoreFileReader files,
    OutboundRequestGuard guard,
    IEnumerable<IQueryDialect> dialects,
    IOptions<Storage.StorageOptions> storage,
    IOntologies ontologies,
    ILogger<DataTableSource> logger) : IDataTableSource
{
    /// <summary>The file types read as CSV.</summary>
    public static readonly IReadOnlyList<string> CsvExtensions = [".csv", ".tsv"];

    // The longest value SQLite may build, so a statement such as randomblob(1e9) fails instead of filling memory.
    private const int SqliteMaxValueLength = 1_000_000;

    // Copies older than this were left behind by a crash.
    private static readonly TimeSpan StaleCopyAge = TimeSpan.FromHours(1);

    /// <inheritdoc />
    public async Task<Table> ReadAsync(DataTableQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var maxRows = Math.Clamp(query.MaxRows, 1, TableLimits.MaxRows);
        var timeout = query.Timeout <= TimeSpan.Zero || query.Timeout > TimeSpan.FromMinutes(5) ? TimeSpan.FromSeconds(30) : query.Timeout;
        using var limit = new CancellationTokenSource(timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit.Token);
        try
        {
            var (table, tokens) = query.Connection.IsEmpty
                ? (await ReadCsvAsync(query, maxRows, linked.Token).ConfigureAwait(false), null)
                : await ReadDatabaseAsync(query, maxRows, timeout, linked.Token).ConfigureAwait(false);
            Log.Read(logger, table.Rows.Count, table.Columns.Count, table.Truncated);
            return await LabelAsync(query, table, tokens, linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (limit.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new WidgetException($"Reading the table took longer than {timeout.TotalSeconds:0} seconds.", "Read fewer rows, add a WHERE, or allow more time in the widget.");
        }
    }

    private async Task<Table> ReadCsvAsync(DataTableQuery query, int maxRows, CancellationToken cancellationToken)
    {
        var (store, path) = StoreFile(query.Store, query.Path, CsvExtensions, "a CSV file");
        var raw = await files.ReadTextAsync(store, path, cancellationToken).ConfigureAwait(false);
        var separator = string.Equals(Path.GetExtension(path), ".tsv", StringComparison.OrdinalIgnoreCase) ? '\t' : CsvDocumentParser.DetectSeparator(raw);

        // The header, the rows kept and one more, to know whether the file had more.
        var rows = CsvDocumentParser.Parse(raw, separator, ParserLimits.MaxCharacters, maxRows + 2);
        if (rows.Count == 0)
        {
            throw new WidgetException($"\"{path}\" has no rows.", "Pick a CSV file whose first line names the columns.");
        }

        var header = rows[0];
        var body = rows.Skip(1).Take(maxRows).Select(row => row.Cast<object?>().ToArray()).ToList();
        var table = TableBuilder.Build(query.Name ?? path, header, [], body, rows.Count - 1 > maxRows);
        return await ConfirmedOnlyAsync(query, store, path, table, cancellationToken).ConfigureAwait(false);
    }

    // A CSV read under an ontology keeps only what it confirmed, as a database read selects only confirmed columns:
    // the file must be a confirmed thing of the store, and its draft or unknown columns are dropped.
    private async Task<Table> ConfirmedOnlyAsync(DataTableQuery query, string store, string path, Table table, CancellationToken cancellationToken)
    {
        if (await OntologyRuleAsync(query, ReferenceSyntax.Store.Reference(store), cancellationToken).ConfigureAwait(false) is not { } rule)
        {
            return table;
        }

        var columns = rule.ConfirmedColumns(path) is { Count: > 0 } confirmed
            ? confirmed
            : throw new WidgetException($"{path} isn't a confirmed thing of the ontology {query.Ontology}, or has no confirmed details.", "Confirm the thing and its details on the Data Map or the Ontologies page first; drafts can't be read.");
        var kept = table.Columns.Select((column, index) => (column, index)).Where(each => columns.Contains(each.column.Name, StringComparer.OrdinalIgnoreCase)).ToList();
        return new Table(
            table.Name,
            [.. kept.Select(each => each.column)],
            [.. table.Rows.Select(row => (IReadOnlyList<object?>)[.. kept.Select(each => row[each.index])])])
        {
            Truncated = table.Truncated,
        };
    }

    // The table, and the tokens of a query the user wrote under an ontology, so its result is labelled by where its values
    // come from (ResultLabels).
    private async Task<(Table Table, IReadOnlyList<QueryToken>? Tokens)> ReadDatabaseAsync(DataTableQuery query, int maxRows, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var name = query.Connection.Name ?? string.Empty;
        var row = await db.Credentials.AsNoTracking().FirstOrDefaultAsync(credential => credential.Name == name, cancellationToken).ConfigureAwait(false)
            ?? throw new WidgetException($"This workspace has no credential named \"{name}\".", "Create a database credential under Credentials, or pick another one in the widget.");
        var (kind, values) = CredentialRows.Open(row, kinds, vault);
        if (kind is not DatabaseCredentialKind)
        {
            throw new WidgetException($"\"{name}\" isn't a database credential.", "Pick a credential of the kind Database, or create one under Credentials.");
        }

        var engine = DatabaseCredentialKind.Engine(values);
        var rule = await OntologyRuleAsync(query, row.Name, cancellationToken).ConfigureAwait(false);
        var sql = Statement(query, engine, rule);
        // Every statement passes QueryGuard in its engine's dialect; an engine without one reads nothing (fail closed).
        var dialect = dialects.FirstOrDefault(each => each.Id == engine)
            ?? throw new WidgetException($"The credential \"{name}\" has no engine NeuRail knows.", "Set its engine to sqlite or sqlserver on the Credentials page.");
        var options = new QueryGuardOptions { RowsCapped = true, Rules = rule is null ? [] : [rule] };
        if (QueryGuard.Check(sql, dialect, options).FirstOrDefault(issue => issue.Severity == IssueSeverity.Error) is { } refused)
        {
            throw new WidgetException($"{refused.Code}: {refused.Message}", refused.Recommendation);
        }

        var tableName = query.Name ?? query.Table ?? "Query";
        var tokens = rule is not null && !string.IsNullOrWhiteSpace(query.Sql) ? dialect.Analyze(sql).Tokens : null;
        return (engine switch
        {
            DatabaseCredentialKind.Sqlite => await ReadSqliteAsync(values, sql, query.Parameters, tableName, maxRows, timeout, cancellationToken).ConfigureAwait(false),
            DatabaseCredentialKind.SqlServer => await ReadSqlServerAsync(values, sql, query.Parameters, tableName, maxRows, timeout, cancellationToken).ConfigureAwait(false),
            _ => throw new WidgetException($"The credential \"{name}\" has no engine NeuRail knows.", "Set its engine to sqlite or sqlserver on the Credentials page."),
        }, tokens);
    }

    // Redaction at the source (spec §5.5b): each column gets its effective label, the stricter of the ontology's label
    // for its detail (or a name that looks personal) and the source's floor, so every text made from the table masks it.
    // With no ontology the columns are tagged by their names and the values read (DEC-108).
    private async Task<Table> LabelAsync(DataTableQuery query, Table table, IReadOnlyList<QueryToken>? tokens, CancellationToken cancellationToken)
    {
        Dictionary<string, Sensitivity>? labels = null;
        if (!string.IsNullOrWhiteSpace(query.Ontology) && await ontologies.FindAsync(query.Ontology, cancellationToken).ConfigureAwait(false) is { } document)
        {
            var source = query.Connection.IsEmpty ? ReferenceSyntax.Store.Reference(query.Store ?? string.Empty) : query.Connection.Name;
            var named = query.Connection.IsEmpty ? query.Path : query.Table;
            labels = new Dictionary<string, Sensitivity>(StringComparer.OrdinalIgnoreCase);
            var stated = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (thing, definition) in document.Classes)
            {
                if (!string.Equals(definition.Annotation(OntologyAnnotations.Source), source, StringComparison.OrdinalIgnoreCase)
                    || (named is not null && !(query.Connection.IsEmpty
                        ? string.Equals(definition.Annotation(OntologyAnnotations.Table), named.Trim(), StringComparison.OrdinalIgnoreCase)
                        : string.Equals(Bare(definition.Annotation(OntologyAnnotations.Table)), Bare(named), StringComparison.OrdinalIgnoreCase))))
                {
                    continue;
                }

                foreach (var (column, label) in OntologySensitivity.Columns(document, thing))
                {
                    labels[column] = labels.TryGetValue(column, out var known) ? SensitivityHints.Stricter(known, label) : label;
                }

                stated.UnionWith(document.SlotNamesOf(thing)
                    .Select(detail => (detail, slot: document.SlotOf(thing, detail)))
                    .Where(each => each.slot is not null && OntologySensitivity.Label(each.slot) is not null)
                    .Select(each => each.slot!.Annotation(OntologyAnnotations.Column) ?? each.detail));
            }

            if (query.TagByHints)
            {
                table = ValueHinted(table, stated);
            }

            if (tokens is not null)
            {
                var confidential = labels.Where(pair => pair.Value == Sensitivity.Confidential).Select(pair => pair.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
                table = ResultLabels.MarkConfidential(table, tokens, confidential);
            }
        }

        return labels is null && !query.TagByHints ? Floored(table, query.Floor) : OntologySensitivity.Apply(table, labels, query.Floor);
    }

    // Under an ontology the value hint still holds for a column whose detail states no sensitivity (DEC-108): attaching
    // an ontology that says nothing about a column of card numbers doesn't unmask it. A stated label wins, so a column is
    // shown by lowering it there, with a reason.
    internal static Table ValueHinted(Table table, HashSet<string> stated)
    {
        var hinted = SensitivityHints.Suggest(table)
            .Where(hint => hint.Reason == SensitivityHintReason.Values && !stated.Contains(hint.Column))
            .Select(hint => hint.Column)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (hinted.Count == 0)
        {
            return table;
        }

        var columns = table.Columns.Select(column => hinted.Contains(column.Name) ? column with { Sensitivity = Sensitivity.Confidential } : column).ToList();
        return new Table(table.Name, columns, table.Rows, table.Sources) { Truncated = table.Truncated };
    }

    // A read whose caller labels the columns itself (DataTableQuery.TagByHints off) gets the floor and nothing else.
    private static Table Floored(Table table, Sensitivity? floor)
    {
        if (floor is not { } least)
        {
            return table;
        }

        var columns = table.Columns.Select(column => column with { Sensitivity = column.Sensitivity is { } own ? SensitivityHints.Stricter(own, least) : least }).ToList();
        return new Table(table.Name, columns, table.Rows, table.Sources) { Truncated = table.Truncated };
    }

    // A table's own name, without a schema or quotes: dbo.[customers] and customers are the same table here, as the
    // ontology rule matches them, so a label can't be missed by how the name is written.
    private static string? Bare(string? name) => name?.Split('.')[^1].Trim().Trim('[', ']', '"', '`');

    // The ontology check for a read that names an ontology; the source is the credential, as neurail.source names it.
    private async Task<OntologyQueryRule?> OntologyRuleAsync(DataTableQuery query, string credential, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(query.Ontology))
        {
            return null;
        }

        var document = await ontologies.FindAsync(query.Ontology, cancellationToken).ConfigureAwait(false)
            ?? throw new WidgetException($"This workspace has no ontology named \"{query.Ontology}\".", "Add it on the Ontologies page, or clear the widget's ontology.");
        return new OntologyQueryRule(document, credential);
    }

    /// <summary>
    /// The statement to run: the query's SELECT, or a SELECT of its table's columns: every column, or with an ontology,
    /// only the columns it has confirmed.
    /// </summary>
    internal static string Statement(DataTableQuery query, string engine, OntologyQueryRule? rule = null)
    {
        if (!string.IsNullOrWhiteSpace(query.Sql))
        {
            return string.IsNullOrWhiteSpace(query.Table)
                ? query.Sql
                : throw new WidgetException("Give a table or a SELECT, not both.", "Clear the table name, or clear the SELECT.");
        }

        var table = query.Table?.Trim() ?? string.Empty;
        var parts = table.Split('.');
        if (table.Length == 0 || parts.Length > 2 || parts.Any(part => part.Length == 0 || part.Length > 128 || part.Any(c => char.IsControl(c) || c is '"' or '[' or ']' or '`' or ';')))
        {
            throw new WidgetException("Give a table name, such as Invoices or dbo.Invoices, or write a SELECT.", "Table names can't hold quotes, brackets or ;.");
        }

        string Quote(string part) => engine == DatabaseCredentialKind.SqlServer ? $"[{part}]" : $"\"{part}\"";
        var from = " FROM " + string.Join('.', parts.Select(Quote));
        if (rule is null)
        {
            return "SELECT *" + from;
        }

        // With an ontology, the table must be a confirmed thing, and only its confirmed columns are read; the guard
        // still checks the statement built here.
        var columns = rule.ConfirmedColumns(table) is { Count: > 0 } confirmed
            ? confirmed
            : throw new WidgetException($"{table} isn't a confirmed thing of the ontology {query.Ontology}, or has no confirmed details.", "Confirm the thing and its details on the Ontologies page first; drafts can't be read.");
        if (columns.Any(column => column.Length > 128 || column.Any(c => char.IsControl(c) || c is '"' or '[' or ']' or '`' or ';')))
        {
            throw new WidgetException($"The ontology {query.Ontology} names a column of {table} that can't be read safely.", "Column names can't hold quotes, brackets or ;. Fix the column on the Ontologies page.");
        }

        return "SELECT " + string.Join(", ", columns.Select(Quote)) + from;
    }

    private Task<Table> ReadSqliteAsync(
        CredentialValues values, string sql, IReadOnlyDictionary<string, object?> parameters, string name, int maxRows, TimeSpan timeout, CancellationToken cancellationToken) =>
        WithSqliteAsync(values, sql, async connection =>
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.CommandTimeout = (int)Math.Ceiling(timeout.TotalSeconds);
            Bind(command, parameters);
            return await ReadAsync(command, name, maxRows, SqliteHint, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    // Opens a private, read-only copy of a SQLite credential's file and runs the action on it.
    private async Task<T> WithSqliteAsync<T>(CredentialValues values, string? statement, Func<SqliteConnection, Task<T>> action, CancellationToken cancellationToken)
    {
        var (store, path) = StoreFile(
            DatabaseCredentialKind.StoreName(values) is { } storeName ? "$store:" + storeName : null,
            values.Get(DatabaseCredentialKind.PathField),
            DatabaseCredentialKind.SqliteExtensions,
            "a SQLite file");

        // A private copy in the data directory (never a shared temp folder): the store's file is never opened in place,
        // and NeuRail's own database can never be reached.
        var folder = CopiesFolder();
        var copy = Path.Join(folder, Guid.NewGuid().ToString("N") + ".db");
        try
        {
            await files.CopyToFileAsync(store, path, copy, cancellationToken).ConfigureAwait(false);
            var connectionString = new SqliteConnectionStringBuilder { DataSource = copy, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString();
            await using var connection = new SqliteConnection(connectionString);
            try
            {
                await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
                SQLitePCL.raw.sqlite3_limit(connection.Handle, SQLitePCL.raw.SQLITE_LIMIT_LENGTH, SqliteMaxValueLength);

                // SQLite's command timeout only covers waiting for a lock, so a long statement is interrupted on
                // cancellation, which also carries the time limit.
                using var interrupt = cancellationToken.Register(static state => SQLitePCL.raw.sqlite3_interrupt((SQLitePCL.sqlite3)state!), connection.Handle);
                await using (var setup = connection.CreateCommand())
                {
                    // query_only refuses writes even if the rule missed one; trusted_schema stops views and triggers in
                    // an uploaded file from calling functions with side effects.
                    setup.CommandText = "PRAGMA query_only = 1; PRAGMA trusted_schema = 0;";
                    await setup.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }

                return await action(connection).ConfigureAwait(false);
            }
            catch (SqliteException exception) when (exception.SqliteErrorCode == SQLitePCL.raw.SQLITE_INTERRUPT)
            {
                throw new OperationCanceledException("The statement was interrupted.", exception, cancellationToken);
            }
            catch (SqliteException exception)
            {
                throw DatabaseErrors.Sqlite(exception.Message, statement, exception, logger);
            }
        }
        finally
        {
            // The connection doesn't pool, so disposing it released the file.
            TryDelete(copy);
        }
    }

    private Task<Table> ReadSqlServerAsync(
        CredentialValues values, string sql, IReadOnlyDictionary<string, object?> parameters, string name, int maxRows, TimeSpan timeout, CancellationToken cancellationToken) =>
        WithSqlServerAsync(values, sql, timeout, async command =>
        {
            command.CommandText = sql;
            Bind(command, parameters);
            return await ReadAsync(command, name, maxRows, SqlServerHint, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    // Opens a SQL Server credential's connection through the outbound guard, in a transaction that is always rolled
    // back, and gives the action a command in it.
    private async Task<T> WithSqlServerAsync<T>(CredentialValues values, string? statement, TimeSpan timeout, Func<DbCommand, Task<T>> action, CancellationToken cancellationToken)
    {
        await using var connection = await SqlServerAddress.OpenAsync(values.Get(DatabaseCredentialKind.ConnectionStringField), guard, timeout, cancellationToken).ConfigureAwait(false);
        await using var transaction = (DbTransaction)await connection.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        try
        {
            await using var command = connection.CreateCommand();
            command.Transaction = (Microsoft.Data.SqlClient.SqlTransaction)transaction;
            command.CommandTimeout = (int)Math.Ceiling(timeout.TotalSeconds);
            return await action(command).ConfigureAwait(false);
        }
        catch (Microsoft.Data.SqlClient.SqlException exception)
        {
            throw DatabaseErrors.SqlServer(exception.Number, exception.Message, statement, exception, logger);
        }
        finally
        {
            // Nothing a statement did is ever kept.
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Runs NeuRail's own fixed statements (the ontology introspectors' schema queries, never user text) on a database
    /// credential, on the same read-only connection a read uses, one table per statement.
    /// </summary>
    /// <param name="credential">The database credential's name.</param>
    /// <param name="statements">The statements for an engine (<c>sqlite</c> or <c>sqlserver</c>).</param>
    /// <param name="maxRows">The most rows per statement.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    /// <returns>The engine and one table per statement.</returns>
    /// <exception cref="WidgetException">The credential doesn't exist, isn't a database, or a statement failed.</exception>
    internal async Task<(string Engine, IReadOnlyList<Table> Tables)> ReadFixedAsync(
        string credential, Func<string, IReadOnlyList<string>> statements, int maxRows, CancellationToken cancellationToken)
    {
        var row = await db.Credentials.AsNoTracking().FirstOrDefaultAsync(each => each.Name == credential, cancellationToken).ConfigureAwait(false)
            ?? throw new WidgetException($"This workspace has no credential named \"{credential}\".", "Create a database credential under Credentials, or pick another one.");
        var (kind, values) = CredentialRows.Open(row, kinds, vault);
        if (kind is not DatabaseCredentialKind)
        {
            throw new WidgetException($"\"{credential}\" isn't a database credential.", "Pick a credential of the kind Database, or create one under Credentials.");
        }

        var engine = DatabaseCredentialKind.Engine(values);
        var timeout = TimeSpan.FromSeconds(30);
        using var limit = new CancellationTokenSource(timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit.Token);
        var token = linked.Token;
        var sql = statements(engine);
        IReadOnlyList<Table> tables = engine switch
        {
            DatabaseCredentialKind.Sqlite => await WithSqliteAsync(values, null, async connection =>
            {
                var read = new List<Table>();
                foreach (var each in sql)
                {
                    await using var command = connection.CreateCommand();
                    command.CommandText = each;
                    read.Add(await ReadAsync(command, "Schema", maxRows, SqliteHint, token).ConfigureAwait(false));
                }

                return read;
            }, token).ConfigureAwait(false),
            DatabaseCredentialKind.SqlServer => await WithSqlServerAsync(values, null, timeout, async command =>
            {
                var read = new List<Table>();
                foreach (var each in sql)
                {
                    command.CommandText = each;
                    read.Add(await ReadAsync(command, "Schema", maxRows, SqlServerHint, token).ConfigureAwait(false));
                }

                return read;
            }, token).ConfigureAwait(false),
            _ => throw new WidgetException($"The credential \"{credential}\" has no engine NeuRail knows.", "Set its engine to sqlite or sqlserver on the Credentials page."),
        };
        return (engine, tables);
    }

    private static async Task<Table> ReadAsync(DbCommand command, string name, int maxRows, Func<string, ColumnType?> hint, CancellationToken cancellationToken)
    {
        // Sequential access lets a long value be read in part, so a huge cell never sits in memory whole.
        await using var reader = await command.ExecuteReaderAsync(System.Data.CommandBehavior.SingleResult | System.Data.CommandBehavior.SequentialAccess, cancellationToken).ConfigureAwait(false);
        var names = Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).Cast<string?>().ToList();
        var hints = Enumerable.Range(0, reader.FieldCount).Select(i => hint(reader.GetDataTypeName(i) ?? string.Empty)).ToList();
        var rows = new List<object?[]>();
        var truncated = false;
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (rows.Count == maxRows)
            {
                truncated = true;
                break;
            }

            var cells = new object?[reader.FieldCount];
            for (var i = 0; i < cells.Length; i++)
            {
                cells[i] = await reader.IsDBNullAsync(i, cancellationToken).ConfigureAwait(false) ? null : Cell(reader, i);
            }

            rows.Add(cells);
        }

        return TableBuilder.Build(name, names, hints, rows, truncated);
    }

    // A cell, with text cut one character past the cell limit (TableBuilder adds the ellipsis) and binary data named,
    // not read. SQL Server text is read in part, so a huge value never sits in memory whole.
    private static object? Cell(DbDataReader reader, int ordinal)
    {
        var type = reader.GetFieldType(ordinal);
        if (type == typeof(byte[]))
        {
            return "(binary data)";
        }

        if (type != typeof(string))
        {
            return reader.GetValue(ordinal);
        }

        if (reader is SqliteDataReader)
        {
            // SQLite builds no value over SqliteMaxValueLength, and its GetChars streams blobs, so text is read whole.
            var text = reader.GetString(ordinal);
            return text.Length > TableLimits.MaxCellLength ? text[..(TableLimits.MaxCellLength + 1)] : text;
        }

        var buffer = new char[TableLimits.MaxCellLength + 1];
        var length = 0;
        while (length < buffer.Length)
        {
            var read = (int)reader.GetChars(ordinal, length, buffer, length, buffer.Length - length);
            if (read == 0)
            {
                break;
            }

            length += read;
        }

        return new string(buffer, 0, length);
    }

    // The folder of private SQLite copies: only this account can open it, and copies a crash left behind are removed.
    private string CopiesFolder()
    {
        var folder = Path.Join(storage.Value.DataDirectory, "tmp", "tables");
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(folder);
        }
        else
        {
            Directory.CreateDirectory(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        foreach (var stale in new DirectoryInfo(folder).EnumerateFiles("*.db").Where(file => DateTime.UtcNow - file.LastWriteTimeUtc > StaleCopyAge))
        {
            TryDelete(stale.FullName);
        }

        return folder;
    }

    // SQLite's declared types, by its type-affinity rules; dates and yes/no by name, since SQLite stores them as text or numbers.
    internal static ColumnType? SqliteHint(string declared)
    {
        var type = declared.ToUpperInvariant();
        return type switch
        {
            _ when type.Contains("BOOL", StringComparison.Ordinal) => ColumnType.YesNo,
            _ when type.Contains("DATE", StringComparison.Ordinal) || type.Contains("TIME", StringComparison.Ordinal) => ColumnType.Date,
            _ when type.Contains("CHAR", StringComparison.Ordinal) || type.Contains("CLOB", StringComparison.Ordinal) || type.Contains("TEXT", StringComparison.Ordinal) => ColumnType.Text,
            _ when type.Contains("INT", StringComparison.Ordinal) || type.Contains("REAL", StringComparison.Ordinal) || type.Contains("FLOA", StringComparison.Ordinal)
                || type.Contains("DOUB", StringComparison.Ordinal) || type.Contains("NUM", StringComparison.Ordinal) || type.Contains("DEC", StringComparison.Ordinal) => ColumnType.Number,
            _ => null,
        };
    }

    internal static ColumnType? SqlServerHint(string declared) => declared.ToLowerInvariant() switch
    {
        "bit" => ColumnType.YesNo,
        "date" or "datetime" or "datetime2" or "smalldatetime" or "datetimeoffset" => ColumnType.Date,
        "tinyint" or "smallint" or "int" or "bigint" or "decimal" or "numeric" or "money" or "smallmoney" or "float" or "real" => ColumnType.Number,
        "char" or "varchar" or "nchar" or "nvarchar" or "text" or "ntext" or "uniqueidentifier" or "xml" => ColumnType.Text,
        _ => null,
    };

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

    private static (string Store, string Path) StoreFile(string? storeField, string? pathField, IReadOnlyList<string> extensions, string what)
    {
        var store = Core.References.ReferenceSyntax.Store.HasReferences(storeField ?? string.Empty)
            ? Core.References.ReferenceSyntax.Store.ReferencedNames(storeField!).FirstOrDefault()
            : storeField?.Trim();
        var path = (pathField ?? string.Empty).Trim().Replace('\\', '/').Trim('/');
        if (string.IsNullOrEmpty(store) || path.Length == 0)
        {
            throw new WidgetException($"Give the store and the path of {what}.", "Pick a store and a file inside it.");
        }

        if (!extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
        {
            throw new WidgetException($"\"{path}\" isn't {what}.", $"Pick a file ending in {string.Join(", ", extensions)}.");
        }

        return (store, path);
    }

    private void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException exception)
        {
            Log.CopyNotDeleted(logger, exception);
        }
        catch (UnauthorizedAccessException exception)
        {
            Log.CopyNotDeleted(logger, exception);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Data Table read {Rows} rows of {Columns} columns (truncated: {Truncated})")]
        public static partial void Read(ILogger logger, int rows, int columns, bool truncated);

        [LoggerMessage(Level = LogLevel.Warning, Message = "A temporary copy of a SQLite file couldn't be deleted")]
        public static partial void CopyNotDeleted(ILogger logger, Exception exception);
    }
}
