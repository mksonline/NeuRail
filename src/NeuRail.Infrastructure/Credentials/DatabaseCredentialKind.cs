using NeuRail.Core.References;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Network;
using NeuRail.Infrastructure.Tables;
using Microsoft.Extensions.AI;

namespace NeuRail.Infrastructure.Credentials;

/// <summary>
/// A database for the Data Table widget (R2.10): a SQLite file in a workspace document store, or a SQL Server whose
/// connection string is a secret. It never reaches a model: <see cref="CreateChatClient"/> refuses. A SQLite file is
/// never a server path, so NeuRail's own database can't be reached through it.
/// </summary>
/// <param name="guard">Checks SQL Server addresses.</param>
public sealed class DatabaseCredentialKind(OutboundRequestGuard guard) : ICredentialKind
{
    /// <summary>The kind id.</summary>
    public const string KindId = "database";

    /// <summary>The engine field: <see cref="Sqlite"/> or <see cref="SqlServer"/>.</summary>
    public const string EngineField = "engine";

    /// <summary>The store field of a SQLite database, as <c>$store:Name</c>.</summary>
    public const string StoreField = "store";

    /// <summary>The file field of a SQLite database: its path inside the store.</summary>
    public const string PathField = "path";

    /// <summary>The secret connection string of a SQL Server database.</summary>
    public const string ConnectionStringField = "connectionString";

    /// <summary>The SQLite engine.</summary>
    public const string Sqlite = "sqlite";

    /// <summary>The SQL Server engine.</summary>
    public const string SqlServer = "sqlserver";

    /// <summary>The file types a SQLite database may have.</summary>
    public static readonly IReadOnlyList<string> SqliteExtensions = [".db", ".sqlite", ".sqlite3"];

    /// <inheritdoc />
    public string Id => KindId;

    /// <inheritdoc />
    public string Name => "Database (SQLite, SQL Server)";

    /// <inheritdoc />
    public IReadOnlyList<CredentialField> Fields { get; } =
    [
        new(EngineField, "Engine") { Required = true, DefaultValue = Sqlite, Placeholder = "sqlite or sqlserver", Description = "sqlite for a database file in a document store; sqlserver for a SQL Server." },
        new(StoreField, "Store (SQLite)") { Placeholder = "e.g. $store:Data", Description = "The document store that holds the SQLite file." },
        new(PathField, "File (SQLite)") { Placeholder = "e.g. invoices.db", Description = "The .db, .sqlite or .sqlite3 file inside the store." },
        new(ConnectionStringField, "Connection string (SQL Server)") { Secret = true, Placeholder = "Server=db.example.com;Database=Sales;User ID=reader;Password=…", Description = "Use a login that can only read. NeuRail also opens it read-only and rolls every query back." },
    ];

    /// <inheritdoc />
    /// <remarks>A SQLite file stays on this server. A SQL Server is local when its address is this computer or a private network address.</remarks>
    public bool IsLocal(CredentialValues values) =>
        Engine(values) == Sqlite
        || (Engine(values) == SqlServer && SqlServerAddress.TryParse(values.Get(ConnectionStringField), out var address, out _) && address.IsLocal(guard));

    /// <inheritdoc />
    public IEnumerable<CredentialProblem> Validate(CredentialValues values)
    {
        ArgumentNullException.ThrowIfNull(values);
        switch (Engine(values))
        {
            case Sqlite:
                if (StoreName(values) is null)
                {
                    yield return new CredentialProblem(StoreField, "Pick the store that holds the SQLite file, written as $store:Name.");
                }

                var path = values.Get(PathField)?.Trim() ?? string.Empty;
                if (path.Length == 0 || !SqliteExtensions.Contains(System.IO.Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
                {
                    yield return new CredentialProblem(PathField, $"Give the SQLite file inside the store, ending in {string.Join(", ", SqliteExtensions)}.");
                }

                break;
            case SqlServer:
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

                break;
            default:
                yield return new CredentialProblem(EngineField, "Write sqlite or sqlserver.");
                break;
        }
    }

    /// <inheritdoc />
    public IChatClient CreateChatClient(CredentialValues values) =>
        throw new WidgetException("A database credential can't talk to a model.", "Pick an Ollama, OpenAI-compatible or Echo credential for this widget; use database credentials in Data Table.");

    /// <inheritdoc />
    public async Task<CredentialTestResult> TestAsync(CredentialValues values, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (Engine(values) != SqlServer)
        {
            return CredentialTestResult.Passed("The settings look right. Data Table opens the SQLite file, read-only, when it runs.");
        }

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

    /// <summary>The engine, in lower case; empty when not set.</summary>
    public static string Engine(CredentialValues values) => (values?.Get(EngineField) ?? string.Empty).Trim().ToLowerInvariant();

    /// <summary>The store that holds a SQLite credential's file, from its store field; <see langword="null"/> for another engine or a bad field.</summary>
    public static string? StoreName(CredentialValues values)
    {
        if (values is null || Engine(values) != Sqlite)
        {
            return null;
        }

        var field = values.Get(StoreField)?.Trim();
        if (string.IsNullOrEmpty(field))
        {
            return null;
        }

        var tokens = ReferenceSyntax.Store.Tokenize(field);
        return tokens is [{ Kind: ReferenceTokenKind.Reference, Name: { } name, Start: 0 }] && tokens[0].Length == field.Length ? name : null;
    }
}
