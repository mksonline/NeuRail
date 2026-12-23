using System.Data.Common;
using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.References;
using NeuRail.Infrastructure.Credentials;
using NeuRail.Infrastructure.DocumentStores;
using NeuRail.Infrastructure.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace NeuRail.Infrastructure.Tables.Engines;

/// <summary>
/// SQLite: a database file in a document store. A read opens a private copy of the file in read-only mode with
/// <c>query_only</c> and an untrusted schema, so the store's file is never opened in place and NeuRail's own database
/// can never be reached.
/// </summary>
/// <param name="dialects">QueryGuard's dialects, SQLite's among them.</param>
/// <param name="storage">The data directory, which holds the private copies.</param>
/// <param name="logger">The logger.</param>
internal sealed partial class SqliteEngine(IEnumerable<IQueryDialect> dialects, IOptions<StorageOptions> storage, ILogger<SqliteEngine> logger) : DatabaseEngine
{
    /// <summary>The store field, as <c>$store:Name</c>.</summary>
    public const string StoreField = "store";

    /// <summary>The file field: its path inside the store.</summary>
    public const string PathField = "path";

    /// <summary>The file types a SQLite database may have.</summary>
    public static readonly IReadOnlyList<string> Extensions = [".db", ".sqlite", ".sqlite3"];

    // The longest value SQLite may build, so a statement such as randomblob(1e9) fails instead of filling memory.
    private const int MaxValueLength = 1_000_000;

    // Copies older than this were left behind by a crash.
    private static readonly TimeSpan StaleCopyAge = TimeSpan.FromHours(1);

    /// <inheritdoc />
    public override string Id => SqliteQueryDialect.DialectId;

    /// <inheritdoc />
    public override string Name => "SQLite";

    /// <inheritdoc />
    public override string Purpose => "a database file in a document store";

    /// <inheritdoc />
    public override IReadOnlyList<CredentialField> Fields { get; } =
    [
        new(StoreField, "Store (SQLite)") { Placeholder = "e.g. $store:Data", Description = "The document store that holds the SQLite file." },
        new(PathField, "File (SQLite)") { Placeholder = "e.g. invoices.db", Description = "The .db, .sqlite or .sqlite3 file inside the store." },
    ];

    /// <inheritdoc />
    public override IQueryDialect? Dialect { get; } = dialects.FirstOrDefault(dialect => dialect.Id == SqliteQueryDialect.DialectId);

    /// <inheritdoc />
    /// <remarks><c>sqlite_master</c> with <c>pragma_table_xinfo</c>, which has generated columns too, and <c>pragma_foreign_key_list</c>.</remarks>
    public override DatabaseSchemaQueries Schema { get; } = new(
        """
        SELECT m.name AS table_name, p.name AS column_name, p.type AS column_type, p.pk AS pk, p."notnull" AS not_null
        FROM sqlite_master AS m JOIN pragma_table_xinfo(m.name) AS p
        WHERE p.hidden <> 1 AND m.type IN ('table', 'view') AND m.name NOT LIKE 'sqlite\_%' ESCAPE '\'
        ORDER BY m.name, p.cid
        """,
        """
        SELECT m.name AS table_name, f."from" AS column_name, f."table" AS target_table
        FROM sqlite_master AS m JOIN pragma_foreign_key_list(m.name) AS f
        WHERE m.type = 'table'
        ORDER BY m.name, f.id, f.seq
        """);

    /// <inheritdoc />
    public override IEnumerable<CredentialProblem> Validate(CredentialValues values)
    {
        if (StoreName(values) is null)
        {
            yield return new CredentialProblem(StoreField, "Pick the store that holds the SQLite file, written as $store:Name.");
        }

        var path = values.Get(PathField)?.Trim() ?? string.Empty;
        if (path.Length == 0 || !Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
        {
            yield return new CredentialProblem(PathField, $"Give the SQLite file inside the store, ending in {string.Join(", ", Extensions)}.");
        }
    }

    /// <inheritdoc />
    /// <remarks>The file stays on this server.</remarks>
    public override bool IsLocal(CredentialValues values) => true;

    /// <inheritdoc />
    public override Task<CredentialTestResult> TestAsync(CredentialValues values, CancellationToken cancellationToken) =>
        Task.FromResult(CredentialTestResult.Passed("The settings look right. Data Table opens the SQLite file, read-only, when it runs."));

    /// <inheritdoc />
    public override IEnumerable<string?> PlaceOf(CredentialValues values) => [values.Get(PathField)?.Trim()];

    /// <inheritdoc />
    public override string? StoreName(CredentialValues values)
    {
        var field = values.Get(StoreField)?.Trim();
        if (string.IsNullOrEmpty(field))
        {
            return null;
        }

        var tokens = ReferenceSyntax.Store.Tokenize(field);
        return tokens is [{ Kind: ReferenceTokenKind.Reference, Name: { } name, Start: 0 }] && tokens[0].Length == field.Length ? name : null;
    }

    /// <inheritdoc />
    public override string Quote(string part) => $"\"{part}\"";

    /// <inheritdoc />
    /// <remarks>By SQLite's type-affinity rules; dates and yes/no by name, since SQLite stores them as text or numbers.</remarks>
    public override ColumnType? ColumnTypeOf(string declared)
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

    /// <inheritdoc />
    public override string? RangeOf(string declared)
    {
        var type = declared.ToUpperInvariant();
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

    /// <inheritdoc />
    public override async Task<T> ReadAsync<T>(
        CredentialValues values, string? statement, TimeSpan timeout, StoreFileReader files, Func<DbCommand, Task<T>> action, CancellationToken cancellationToken)
    {
        var (store, path) = StoreFile(values);

        // A private copy in the data directory (never a shared temp folder): the store's file is never opened in place,
        // and NeuRail's own database can never be reached.
        var copy = Path.Join(CopiesFolder(), Guid.NewGuid().ToString("N") + ".db");
        try
        {
            await files.CopyToFileAsync(store, path, copy, cancellationToken).ConfigureAwait(false);
            var connectionString = new SqliteConnectionStringBuilder { DataSource = copy, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString();
            await using var connection = new SqliteConnection(connectionString);
            try
            {
                await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
                SQLitePCL.raw.sqlite3_limit(connection.Handle, SQLitePCL.raw.SQLITE_LIMIT_LENGTH, MaxValueLength);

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
                command.CommandTimeout = (int)Math.Ceiling(timeout.TotalSeconds);
                return await action(command).ConfigureAwait(false);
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

    /// <inheritdoc />
    /// <remarks>SQLite's authorizer, while it compiles the command.</remarks>
    public override string? FirstUnconfirmed(DbCommand command, OntologyQueryRule rule, CancellationToken cancellationToken) =>
        SqliteReads.FirstUnconfirmed((SqliteCommand)command, rule, cancellationToken);

    /// <inheritdoc />
    /// <remarks>SQLite builds no value over its length limit, and its GetChars streams blobs, so text is read whole.</remarks>
    public override string ReadText(DbDataReader reader, int ordinal, int max)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var text = reader.GetString(ordinal);
        return text.Length > max ? text[..max] : text;
    }

    /// <inheritdoc />
    /// <remarks>The store file's SHA-256.</remarks>
    public override async Task<string?> ChangeTokenAsync(CredentialValues values, StoreFileReader files, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(files);
        var (store, path) = StoreFile(values);
        return await files.HashAsync(store, path, cancellationToken).ConfigureAwait(false);
    }

    private (string Store, string Path) StoreFile(CredentialValues values) => StoreFileReader.Locate(
        StoreName(values) is { } store ? ReferenceSyntax.Store.Reference(store) : null, values.Get(PathField), Extensions, "a SQLite file");

    // The folder of private copies: only this account can open it, and copies a crash left behind are removed.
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
        [LoggerMessage(Level = LogLevel.Warning, Message = "A temporary copy of a SQLite file couldn't be deleted")]
        public static partial void CopyNotDeleted(ILogger logger, Exception exception);
    }
}
