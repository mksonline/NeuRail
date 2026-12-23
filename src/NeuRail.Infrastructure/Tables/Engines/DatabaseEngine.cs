using System.Data.Common;
using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Credentials;
using NeuRail.Infrastructure.DocumentStores;

namespace NeuRail.Infrastructure.Tables.Engines;

/// <summary>
/// A database engine (AR-F15, DEC-128): everything that differs between SQLite, SQL Server and the next one. The
/// credential form, the Data Table reader, the ontology introspector and QueryGuard ask the engine and never look at its
/// name, so a new engine is one class and one registration
/// (<c>services.AddSingleton&lt;DatabaseEngine, PostgreSqlEngine&gt;()</c>). An engine is stateless and a singleton, as a
/// credential kind is.
/// </summary>
internal abstract class DatabaseEngine
{
    /// <summary>Gets the stable id, stored in a database credential's engine field, for example <c>sqlite</c>.</summary>
    public abstract string Id { get; }

    /// <summary>Gets the display name, for example <c>SQLite</c>.</summary>
    public abstract string Name { get; }

    /// <summary>Gets when to pick it, as the engine field's help says it after the id: <c>a SQL Server</c>.</summary>
    public abstract string Purpose { get; }

    /// <summary>Gets the credential fields it needs besides the engine itself. Field ids are shared by every engine's form, so each is its own.</summary>
    public abstract IReadOnlyList<CredentialField> Fields { get; }

    /// <summary>Gets its language for QueryGuard; <see langword="null"/> when this server has none for it, and then nothing is read.</summary>
    public abstract IQueryDialect? Dialect { get; }

    /// <summary>Gets the fixed statements that read its structure.</summary>
    public abstract DatabaseSchemaQueries Schema { get; }

    /// <summary>Checks a credential's values beyond required fields.</summary>
    /// <param name="values">The credential's values.</param>
    /// <returns>The problems found; none when the values are usable.</returns>
    public abstract IEnumerable<CredentialProblem> Validate(CredentialValues values);

    /// <summary>Whether data read with these values stays on this computer or its network.</summary>
    /// <param name="values">The credential's values.</param>
    /// <returns><see langword="false"/> when it comes from outside.</returns>
    public abstract bool IsLocal(CredentialValues values);

    /// <summary>Checks that the database answers, for the Test button.</summary>
    /// <param name="values">The credential's values.</param>
    /// <param name="cancellationToken">Cancels the check.</param>
    /// <returns>Whether it worked, written for the user.</returns>
    public abstract Task<CredentialTestResult> TestAsync(CredentialValues values, CancellationToken cancellationToken);

    /// <summary>
    /// The document store its data is read from, when the database is a file in one: a run is then limited by what the
    /// store allows and how it is labelled.
    /// </summary>
    /// <param name="values">The credential's values.</param>
    /// <returns>The store's name; <see langword="null"/> for a server, or when the field is bad.</returns>
    public virtual string? StoreName(CredentialValues values) => null;

    /// <summary>
    /// What says which database the values open, besides its store, so a credential pointed at another one is noticed.
    /// Kept only as a hash. By default it is every value but the secrets; an engine whose secret says it takes that apart.
    /// </summary>
    /// <param name="values">The credential's values.</param>
    /// <returns>The parts, in a fixed order.</returns>
    public virtual IEnumerable<string?> PlaceOf(CredentialValues values) => Fields.Where(field => !field.Secret).Select(field => values.Get(field.Id));

    /// <summary>Quotes one part of a name. The caller has refused names that hold quotes, brackets or <c>;</c>.</summary>
    /// <param name="part">A schema, table or column.</param>
    /// <returns>The quoted name.</returns>
    public abstract string Quote(string part);

    /// <summary>The column type a declared type stands for.</summary>
    /// <param name="declared">The type as the database names it.</param>
    /// <returns>The type; <see langword="null"/> to infer it from the values.</returns>
    public abstract ColumnType? ColumnTypeOf(string declared);

    /// <summary>The LinkML type a declared type stands for, in a drafted ontology.</summary>
    /// <param name="declared">The type as the database names it.</param>
    /// <returns>The type; <see langword="null"/> for text.</returns>
    public abstract string? RangeOf(string declared);

    /// <summary>
    /// Opens the database read-only, hands the caller a command on it, and closes it. This is the only way in: the
    /// connection refuses or undoes every write, and a failure becomes a message without the database's own text
    /// (<see cref="DatabaseErrors"/>, DEC-110).
    /// </summary>
    /// <typeparam name="T">What is read.</typeparam>
    /// <param name="values">The credential's values.</param>
    /// <param name="statement">The user's statement, which a failure may name words of; <see langword="null"/> for NeuRail's own.</param>
    /// <param name="timeout">The longest a statement may take.</param>
    /// <param name="files">The caller's workspace's store files, for a database that is a file.</param>
    /// <param name="action">Runs statements with the command, one after the other.</param>
    /// <param name="cancellationToken">Cancels the read, also in the middle of a statement.</param>
    /// <returns>What the action read.</returns>
    /// <exception cref="WidgetException">The database can't be opened, or refused the statement.</exception>
    public abstract Task<T> ReadAsync<T>(
        CredentialValues values, string? statement, TimeSpan timeout, StoreFileReader files, Func<DbCommand, Task<T>> action, CancellationToken cancellationToken);

    /// <summary>
    /// The second wall of the ontology check (DEC-131): what the engine itself would read for the command, before it runs.
    /// QueryGuard reads a query's text; here the engine, or its own parser, says which tables and columns the text means,
    /// and each must be confirmed. Called on the open connection of a read under an ontology, with the command's text set.
    /// What the engine can't tell counts as unconfirmed.
    /// </summary>
    /// <param name="command">The command about to run. It isn't run here.</param>
    /// <param name="rule">The ontology's rule for the source being read.</param>
    /// <param name="cancellationToken">Ends the check at the read's time limit.</param>
    /// <returns>The first table, column or form that isn't confirmed; <see langword="null"/> when the command may run.</returns>
    public abstract string? FirstUnconfirmed(DbCommand command, OntologyQueryRule rule, CancellationToken cancellationToken);

    /// <summary>
    /// Reads a text cell, at most <paramref name="max"/> characters of it. By default it is read in part, so a huge
    /// value never sits in memory whole.
    /// </summary>
    /// <param name="reader">The reader, on a row.</param>
    /// <param name="ordinal">The column.</param>
    /// <param name="max">The most characters.</param>
    /// <returns>The text.</returns>
    public virtual string ReadText(DbDataReader reader, int ordinal, int max)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var buffer = new char[max];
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

    /// <summary>
    /// A token that changes when the data does, for the freshness rule of M44; nothing asks for it before that. It holds
    /// no data.
    /// </summary>
    /// <param name="values">The credential's values.</param>
    /// <param name="files">The caller's workspace's store files.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The token; <see langword="null"/> when the engine can't tell, so a read is never taken as fresh.</returns>
    public virtual Task<string?> ChangeTokenAsync(CredentialValues values, StoreFileReader files, CancellationToken cancellationToken) => Task.FromResult<string?>(null);
}

/// <summary>
/// The fixed statements that read a database's structure: NeuRail's own, never a user's text.
/// </summary>
/// <param name="Columns">One row per column: <c>table_name, column_name, column_type, pk, not_null</c>.</param>
/// <param name="Links">One row per foreign key column: <c>table_name, column_name, target_table</c>.</param>
internal sealed record DatabaseSchemaQueries(string Columns, string Links);
