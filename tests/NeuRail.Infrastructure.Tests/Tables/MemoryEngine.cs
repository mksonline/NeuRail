using System.Data.Common;
using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Infrastructure.Credentials;
using NeuRail.Infrastructure.DocumentStores;
using NeuRail.Infrastructure.Tables.Engines;
using Microsoft.Data.Sqlite;

namespace NeuRail.Infrastructure.Tests.Tables;

/// <summary>
/// A third database engine (R5.1): a database made in memory for each read, which quotes names with backticks. This
/// class and one registration are all it takes; nothing in <c>src</c> knows it.
/// </summary>
internal class MemoryEngine : DatabaseEngine
{
    public const string DatasetField = "dataset";

    public override string Id => "memory";

    public override string Name => "Memory";

    public override string Purpose => "a dataset made in memory";

    public override IReadOnlyList<CredentialField> Fields { get; } = [new(DatasetField, "Dataset (Memory)")];

    public override IQueryDialect? Dialect { get; } = new SpyDialect();

    /// <summary>What QueryGuard was asked to read in this engine's language.</summary>
    public IReadOnlyList<string> Guarded => ((SpyDialect)Dialect!).Queries;

    public override DatabaseSchemaQueries Schema { get; } = new(
        "SELECT 'planets' AS table_name, 'name' AS column_name, 'WORD' AS column_type, 1 AS pk, 1 AS not_null UNION ALL SELECT 'planets', 'moons', 'COUNT', 0, 0",
        "SELECT '' AS table_name, '' AS column_name, '' AS target_table WHERE 1 = 0");

    public override IEnumerable<CredentialProblem> Validate(CredentialValues values) =>
        values.Get(DatasetField) == "planets" ? [] : [new CredentialProblem(DatasetField, "The only dataset is planets.")];

    public override bool IsLocal(CredentialValues values) => true;

    public override Task<CredentialTestResult> TestAsync(CredentialValues values, CancellationToken cancellationToken) => Task.FromResult(CredentialTestResult.Passed("It's in memory."));

    public override string Quote(string part) => $"`{part}`";

    public override ColumnType? ColumnTypeOf(string declared) => declared == "COUNT" ? ColumnType.Number : null;

    public override string? RangeOf(string declared) => declared == "COUNT" ? "integer" : null;

    public override string? FirstUnconfirmed(DbCommand command, OntologyQueryRule rule, CancellationToken cancellationToken) =>
        SqliteReads.FirstUnconfirmed((SqliteCommand)command, rule, cancellationToken);

    // Like SqliteEngine: this provider's GetChars asks for column metadata, which crashes on a value no table holds.
    public override string ReadText(DbDataReader reader, int ordinal, int max)
    {
        var text = reader.GetString(ordinal);
        return text.Length > max ? text[..max] : text;
    }

    public override async Task<T> ReadAsync<T>(
        CredentialValues values, string? statement, TimeSpan timeout, StoreFileReader files, Func<DbCommand, Task<T>> action, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:;Pooling=False");
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "CREATE TABLE planets (name WORD, moons COUNT); INSERT INTO planets VALUES ('Earth', 1), ('Mars', 2); PRAGMA query_only = 1;";
        await command.ExecuteNonQueryAsync(cancellationToken);
        return await action(command);
    }

    private sealed class SpyDialect : IQueryDialect
    {
        private readonly SqliteQueryDialect _sqlite = new();

        public List<string> Queries { get; } = [];

        public string Id => "memory";

        public QueryAnalysis Analyze(string query)
        {
            Queries.Add(query);
            return _sqlite.Analyze(query);
        }
    }
}

/// <summary>An engine whose query language this server can't check.</summary>
internal sealed class MuteEngine : MemoryEngine
{
    public override string Id => "mute";

    public override string Name => "Mute";

    public override IQueryDialect? Dialect => null;
}
