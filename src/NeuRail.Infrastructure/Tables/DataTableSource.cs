using System.Data.Common;
using System.Globalization;
using System.Text;
using NeuRail.Core.Data;
using NeuRail.Core.Services;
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
/// statement passes <see cref="ISqlRule"/> first, at this one place. Then the connection itself is read-only: SQLite
/// opens a private copy of the file in read-only mode with <c>query_only</c> and an untrusted schema; SQL Server reads in
/// a transaction that is always rolled back. Reads stop at the row cap and the time limit.
/// </summary>
/// <param name="db">The workspace-scoped database.</param>
/// <param name="kinds">The credential kinds.</param>
/// <param name="vault">Decrypts credential secrets.</param>
/// <param name="stores">The workspace's document stores.</param>
/// <param name="guard">Checks SQL Server addresses.</param>
/// <param name="rule">The SQL rule.</param>
/// <param name="storeOptions">The largest store file, which also caps a SQLite or CSV file.</param>
/// <param name="storage">The data directory, which holds the private copies of SQLite files.</param>
/// <param name="logger">The logger: ids and counts only.</param>
internal sealed partial class DataTableSource(
    NeuRailDbContext db,
    CredentialKindRegistry kinds,
    CredentialVault vault,
    IDocumentStores stores,
    OutboundRequestGuard guard,
    ISqlRule rule,
    IOptions<DocumentStoreOptions> storeOptions,
    IOptions<Storage.StorageOptions> storage,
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
            var table = query.Connection.IsEmpty
                ? await ReadCsvAsync(query, maxRows, linked.Token).ConfigureAwait(false)
                : await ReadDatabaseAsync(query, maxRows, timeout, linked.Token).ConfigureAwait(false);
            Log.Read(logger, table.Rows.Count, table.Columns.Count, table.Truncated);
            return table;
        }
        catch (OperationCanceledException) when (limit.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new WidgetException($"Reading the table took longer than {timeout.TotalSeconds:0} seconds.", "Read fewer rows, add a WHERE, or allow more time in the widget.");
        }
    }

    private async Task<Table> ReadCsvAsync(DataTableQuery query, int maxRows, CancellationToken cancellationToken)
    {
        var (store, path) = StoreFile(query.Store, query.Path, CsvExtensions, "a CSV file");
        var raw = await ReadTextAsync(store, path, cancellationToken).ConfigureAwait(false);
        var separator = string.Equals(Path.GetExtension(path), ".tsv", StringComparison.OrdinalIgnoreCase) ? '\t' : CsvDocumentParser.DetectSeparator(raw);
        var rows = CsvDocumentParser.Parse(raw, separator, ParserLimits.MaxCharacters);
        if (rows.Count == 0)
        {
            throw new WidgetException($"\"{path}\" has no rows.", "Pick a CSV file whose first line names the columns.");
        }

        var header = rows[0];
        var body = rows.Skip(1).Take(maxRows).Select(row => row.Cast<object?>().ToArray()).ToList();
        return TableBuilder.Build(query.Name ?? path, header, [], body, rows.Count - 1 > maxRows);
    }

    private async Task<Table> ReadDatabaseAsync(DataTableQuery query, int maxRows, TimeSpan timeout, CancellationToken cancellationToken)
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
        var sql = Statement(query, engine);
        if (rule.Refuse(sql) is { } refused)
        {
            throw new WidgetException(refused, "Write a single SELECT that only reads.");
        }

        var tableName = query.Name ?? query.Table ?? "Query";
        return engine switch
        {
            DatabaseCredentialKind.Sqlite => await ReadSqliteAsync(values, sql, query.Parameters, tableName, maxRows, timeout, cancellationToken).ConfigureAwait(false),
            DatabaseCredentialKind.SqlServer => await ReadSqlServerAsync(values, sql, query.Parameters, tableName, maxRows, timeout, cancellationToken).ConfigureAwait(false),
            _ => throw new WidgetException($"The credential \"{name}\" has no engine NeuRail knows.", "Set its engine to sqlite or sqlserver on the Credentials page."),
        };
    }

    /// <summary>The statement to run: the query's SELECT, or a SELECT of every column of its table.</summary>
    internal static string Statement(DataTableQuery query, string engine)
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

        var quoted = parts.Select(part => engine == DatabaseCredentialKind.SqlServer ? $"[{part}]" : $"\"{part}\"");
        return "SELECT * FROM " + string.Join('.', quoted);
    }

    private async Task<Table> ReadSqliteAsync(
        CredentialValues values, string sql, IReadOnlyDictionary<string, object?> parameters, string name, int maxRows, TimeSpan timeout, CancellationToken cancellationToken)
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
            await CopyAsync(store, path, copy, cancellationToken).ConfigureAwait(false);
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

                await using var command = connection.CreateCommand();
                command.CommandText = sql;
                command.CommandTimeout = (int)Math.Ceiling(timeout.TotalSeconds);
                Bind(command, parameters);
                return await ReadAsync(command, name, maxRows, SqliteHint, cancellationToken).ConfigureAwait(false);
            }
            catch (SqliteException exception) when (exception.SqliteErrorCode == SQLitePCL.raw.SQLITE_INTERRUPT)
            {
                throw new OperationCanceledException("The statement was interrupted.", exception, cancellationToken);
            }
            catch (SqliteException exception)
            {
                throw new WidgetException($"SQLite couldn't run the statement: {exception.Message}", "Check the table and column names, and that the statement only reads.", exception);
            }
        }
        finally
        {
            // The connection doesn't pool, so disposing it released the file.
            TryDelete(copy);
        }
    }

    private async Task<Table> ReadSqlServerAsync(
        CredentialValues values, string sql, IReadOnlyDictionary<string, object?> parameters, string name, int maxRows, TimeSpan timeout, CancellationToken cancellationToken)
    {
        await using var connection = await SqlServerAddress.OpenAsync(values.Get(DatabaseCredentialKind.ConnectionStringField), guard, timeout, cancellationToken).ConfigureAwait(false);
        await using var transaction = (DbTransaction)await connection.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        try
        {
            await using var command = connection.CreateCommand();
            command.Transaction = (Microsoft.Data.SqlClient.SqlTransaction)transaction;
            command.CommandText = sql;
            command.CommandTimeout = (int)Math.Ceiling(timeout.TotalSeconds);
            Bind(command, parameters);
            return await ReadAsync(command, name, maxRows, SqlServerHint, cancellationToken).ConfigureAwait(false);
        }
        catch (Microsoft.Data.SqlClient.SqlException exception)
        {
            throw new WidgetException($"SQL Server couldn't run the statement: {exception.Message}", "Check the table and column names, and that the statement only reads.", exception);
        }
        finally
        {
            // Nothing a statement did is ever kept.
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
        }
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

    private static void Bind(DbCommand command, IReadOnlyDictionary<string, object?> parameters)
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

    private async Task<string> ReadTextAsync(string store, string path, CancellationToken cancellationToken)
    {
        await using var content = await Open(store, path, cancellationToken).ConfigureAwait(false);
        using var limited = new MemoryStream();
        await CopyLimitedAsync(content, limited, path, cancellationToken).ConfigureAwait(false);
        limited.Position = 0;
        using var reader = new StreamReader(limited, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task CopyAsync(string store, string path, string target, CancellationToken cancellationToken)
    {
        await using var content = await Open(store, path, cancellationToken).ConfigureAwait(false);
        await using var file = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        await CopyLimitedAsync(content, file, path, cancellationToken).ConfigureAwait(false);
    }

    private async Task<Stream> Open(string store, string path, CancellationToken cancellationToken)
    {
        try
        {
            return await stores.OpenReadAsync(store, path, cancellationToken).ConfigureAwait(false);
        }
        catch (DocumentStoreException exception)
        {
            throw new WidgetException(exception.Message, "Check the store and the file on the Document Stores page.", exception);
        }
    }

    private async Task CopyLimitedAsync(Stream source, Stream target, string path, CancellationToken cancellationToken)
    {
        var max = storeOptions.Value.MaxFileBytes;
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            total += read;
            if (total > max)
            {
                throw new WidgetException($"\"{path}\" is larger than {max / (1024 * 1024)} MB.", "Use a smaller file, or ask whoever runs this server to raise the store file limit.");
            }

            await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }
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
