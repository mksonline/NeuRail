using System.Data.Common;
using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Credentials;
using NeuRail.Infrastructure.DocumentStores;
using NeuRail.Infrastructure.Network;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;

namespace NeuRail.Infrastructure.Tables.Engines;

/// <summary>
/// SQL Server, through a secret connection string: opened by <see cref="SqlServerAddress"/> behind the outbound guard,
/// and read in a transaction that is always rolled back.
/// </summary>
/// <param name="dialects">QueryGuard's dialects, SQL Server's among them.</param>
/// <param name="guard">Checks the server's address.</param>
/// <param name="logger">The logger.</param>
internal sealed class SqlServerEngine(IEnumerable<IQueryDialect> dialects, OutboundRequestGuard guard, ILogger<SqlServerEngine> logger) : DatabaseEngine
{
    /// <summary>The secret connection string.</summary>
    public const string ConnectionStringField = "connectionString";

    /// <inheritdoc />
    public override string Id => SqlServerQueryDialect.DialectId;

    /// <inheritdoc />
    public override string Name => "SQL Server";

    /// <inheritdoc />
    public override string Purpose => "a SQL Server";

    /// <inheritdoc />
    public override IReadOnlyList<CredentialField> Fields { get; } =
    [
        new(ConnectionStringField, "Connection string (SQL Server)") { Secret = true, Placeholder = "Server=db.example.com;Database=Sales;User ID=reader;Password=…", Description = "Use a login that can only read. NeuRail also opens it read-only and rolls every query back." },
    ];

    /// <inheritdoc />
    public override IQueryDialect? Dialect { get; } = dialects.FirstOrDefault(dialect => dialect.Id == SqlServerQueryDialect.DialectId);

    /// <inheritdoc />
    /// <remarks><c>INFORMATION_SCHEMA</c> views only (DEC-075).</remarks>
    public override DatabaseSchemaQueries Schema { get; } = new(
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
        """);

    /// <inheritdoc />
    public override IEnumerable<CredentialProblem> Validate(CredentialValues values)
    {
        var text = values.Get(ConnectionStringField);
        if (string.IsNullOrWhiteSpace(text))
        {
            // An edit may keep the stored secret; the service only calls Validate with the values it will save.
            yield return new CredentialProblem(ConnectionStringField, "Enter the SQL Server connection string.");
        }
        else if (!SqlServerAddress.TryParse(text, out var address, out var problem))
        {
            yield return new CredentialProblem(ConnectionStringField, problem);
        }
        else if (address.CheckLiteral(guard) is { } blocked)
        {
            yield return new CredentialProblem(ConnectionStringField, blocked);
        }
        else if (!address.Encrypted && !address.IsLocal(guard))
        {
            yield return new CredentialProblem(
                ConnectionStringField,
                $"Turn encryption on (Encrypt=True): the password would cross the network to {address.Host} unencrypted. Unencrypted connections are allowed only to this computer or a private network address.");
        }
        else if (address.Builder.TrustServerCertificate && !address.IsLocal(guard))
        {
            yield return new CredentialProblem(
                ConnectionStringField,
                $"Remove TrustServerCertificate: without a certificate check, anyone between NeuRail and {address.Host} could read the password. It's allowed only for this computer or a private network address.");
        }
    }

    /// <inheritdoc />
    /// <remarks>The server and the database; with no database named, the login's own is opened.</remarks>
    public override IEnumerable<string?> PlaceOf(CredentialValues values)
    {
        if (!SqlServerAddress.TryParse(values.Get(ConnectionStringField), out var address, out _))
        {
            return base.PlaceOf(values);
        }

        var builder = address.Builder;
        return [builder.DataSource.Trim().ToUpperInvariant(), builder.InitialCatalog, builder.AttachDBFilename, builder.InitialCatalog.Length == 0 ? builder.UserID : null];
    }

    /// <inheritdoc />
    /// <remarks>Local when the server's address is this computer or a private network address.</remarks>
    public override bool IsLocal(CredentialValues values) =>
        SqlServerAddress.TryParse(values.Get(ConnectionStringField), out var address, out _) && address.IsLocal(guard);

    /// <inheritdoc />
    public override async Task<CredentialTestResult> TestAsync(CredentialValues values, CancellationToken cancellationToken)
    {
        try
        {
            await using var connection = await SqlServerAddress.OpenAsync(values.Get(ConnectionStringField), guard, HttpCredentialKind.TestTimeout, cancellationToken).ConfigureAwait(false);
            return CredentialTestResult.Passed($"Connected to {connection.DataSource}, read-only.");
        }
        catch (WidgetException exception)
        {
            return CredentialTestResult.Failed(exception.Message, exception.Recommendation ?? "Check the connection string.");
        }
    }

    /// <inheritdoc />
    public override string Quote(string part) => $"[{part}]";

    /// <inheritdoc />
    public override ColumnType? ColumnTypeOf(string declared) => declared.ToLowerInvariant() switch
    {
        "bit" => ColumnType.YesNo,
        "date" or "datetime" or "datetime2" or "smalldatetime" or "datetimeoffset" => ColumnType.Date,
        "tinyint" or "smallint" or "int" or "bigint" or "decimal" or "numeric" or "money" or "smallmoney" or "float" or "real" => ColumnType.Number,
        "char" or "varchar" or "nchar" or "nvarchar" or "text" or "ntext" or "uniqueidentifier" or "xml" => ColumnType.Text,
        _ => null,
    };

    /// <inheritdoc />
    public override string? RangeOf(string declared) => declared.ToUpperInvariant() switch
    {
        "BIT" => "boolean",
        "DATE" => "date",
        "DATETIME" or "DATETIME2" or "SMALLDATETIME" or "DATETIMEOFFSET" => "datetime",
        "TINYINT" or "SMALLINT" or "INT" or "BIGINT" => "integer",
        "DECIMAL" or "NUMERIC" or "MONEY" or "SMALLMONEY" => "decimal",
        "FLOAT" or "REAL" => "float",
        _ => null,
    };

    /// <inheritdoc />
    public override async Task<T> ReadAsync<T>(
        CredentialValues values, string? statement, TimeSpan timeout, StoreFileReader files, Func<DbCommand, Task<T>> action, CancellationToken cancellationToken)
    {
        await using var connection = await SqlServerAddress.OpenAsync(values.Get(ConnectionStringField), guard, timeout, cancellationToken).ConfigureAwait(false);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        try
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandTimeout = (int)Math.Ceiling(timeout.TotalSeconds);
            return await action(command).ConfigureAwait(false);
        }
        catch (SqlException exception)
        {
            throw DatabaseErrors.SqlServer(exception.Number, exception.Message, statement, exception, logger);
        }
        finally
        {
            // Nothing a statement did is ever kept.
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    /// <remarks>Microsoft's own parser: SQL Server has no authorizer, and its parsed query says what each name is.</remarks>
    public override string? FirstUnconfirmed(DbCommand command, OntologyQueryRule rule, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        return SqlServerReads.FirstUnconfirmed(command.CommandText, rule);
    }
}
