using NeuRail.Core.Ontology;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Tables.Engines;
using Microsoft.Extensions.AI;

namespace NeuRail.Infrastructure.Credentials;

/// <summary>
/// A database for the Data Table widget (R2.10): one of this server's database engines (DEC-128), such as a SQLite file in
/// a workspace document store or a SQL Server whose connection string is a secret. The engine named in
/// <see cref="EngineField"/> gives the fields, the checks and the test. It never reaches a model:
/// <see cref="CreateChatClient"/> refuses.
/// </summary>
public sealed class DatabaseCredentialKind : ICredentialKind
{
    /// <summary>The kind id.</summary>
    public const string KindId = "database";

    /// <summary>The engine field: the id of a database engine, such as <c>sqlite</c>.</summary>
    public const string EngineField = "engine";

    private readonly DatabaseEngines _engines;

    /// <summary>Creates the kind.</summary>
    /// <param name="engines">The database engines this server offers.</param>
    internal DatabaseCredentialKind(DatabaseEngines engines)
    {
        ArgumentNullException.ThrowIfNull(engines);
        _engines = engines;
        Name = $"Database ({string.Join(", ", engines.All.Select(engine => engine.Name))})";
        Fields =
        [
            new CredentialField(EngineField, "Engine")
            {
                Required = true,
                DefaultValue = engines.All.FirstOrDefault()?.Id,
                Placeholder = engines.Choices,
                Description = string.Join("; ", engines.All.Select(engine => $"{engine.Id} for {engine.Purpose}")) + ".",
            },
            .. engines.All.SelectMany(engine => engine.Fields),
        ];
    }

    /// <inheritdoc />
    public string Id => KindId;

    /// <inheritdoc />
    /// <remarks>A database isn't an assistant: it stays a credential, whole, until data connections come (M46).</remarks>
    public bool IsAssistant => false;

    /// <inheritdoc />
    public string Name { get; }

    /// <inheritdoc />
    public IReadOnlyList<CredentialField> Fields { get; }

    /// <summary>Gets the engine ids to choose from, for a message: <c>sqlite or sqlserver</c>.</summary>
    internal string Choices => _engines.Choices;

    /// <inheritdoc />
    public bool IsLocal(CredentialValues values) => EngineOf(values)?.IsLocal(values) ?? false;

    /// <inheritdoc />
    public IEnumerable<CredentialProblem> Validate(CredentialValues values)
    {
        ArgumentNullException.ThrowIfNull(values);
        return EngineOf(values)?.Validate(values) ?? [new CredentialProblem(EngineField, $"Write {_engines.Choices}.")];
    }

    /// <inheritdoc />
    public IChatClient CreateChatClient(CredentialValues values) =>
        throw new WidgetException("A database credential can't talk to a model.", "Pick an Ollama, OpenAI-compatible or Echo credential for this widget; use database credentials in Data Table.");

    /// <inheritdoc />
    public Task<CredentialTestResult> TestAsync(CredentialValues values, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(values);
        return EngineOf(values)?.TestAsync(values, cancellationToken)
            ?? Task.FromResult(CredentialTestResult.Failed("The credential has no engine NeuRail knows.", $"Set its engine to {_engines.Choices}."));
    }

    /// <summary>The language QueryGuard reads a credential's queries in.</summary>
    /// <param name="values">The credential's values.</param>
    /// <returns>The dialect; <see langword="null"/> when the engine is unknown or has none.</returns>
    public IQueryDialect? DialectOf(CredentialValues values) => EngineOf(values)?.Dialect;

    /// <summary>The document store a credential's data is read from, when its database is a file in one.</summary>
    /// <param name="values">The credential's values.</param>
    /// <returns>The store's name; <see langword="null"/> for a server, or when the field is bad.</returns>
    public string? StoreName(CredentialValues values) => EngineOf(values)?.StoreName(values);

    /// <summary>The engine a credential names; <see langword="null"/> when this server doesn't offer it.</summary>
    /// <param name="values">The credential's values.</param>
    /// <returns>The engine.</returns>
    internal DatabaseEngine? EngineOf(CredentialValues values) => _engines.Find(values?.Get(EngineField)?.Trim().ToLowerInvariant());
}
