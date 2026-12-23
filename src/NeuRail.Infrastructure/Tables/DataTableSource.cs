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
using NeuRail.Infrastructure.Tables.Engines;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace NeuRail.Infrastructure.Tables;

/// <summary>
/// Reads tables for the Data Table widget (R2.10) from the current workspace: a CSV file or an Excel sheet in a document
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
/// <param name="logger">The logger: ids and counts only.</param>
internal sealed partial class DataTableSource(
    NeuRailDbContext db,
    CredentialKindRegistry kinds,
    CredentialVault vault,
    StoreFileReader files,
    TableFileReader tableFiles,
    IOntologies ontologies,
    ILogger<DataTableSource> logger) : IDataTableSource
{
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
        try
        {
            Table table;
            var named = query.Table;
            IReadOnlyList<QueryToken>? tokens = null;
            if (query.Connection.IsEmpty)
            {
                (table, named) = await ReadFileAsync(query, maxRows, linked.Token).ConfigureAwait(false);
            }
            else
            {
                (table, tokens) = await ReadDatabaseAsync(query, maxRows, timeout, linked.Token).ConfigureAwait(false);
            }

            Log.Read(logger, table.Rows.Count, table.Columns.Count, table.Truncated);
            return await LabelAsync(query, table, named, tokens, linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (limit.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new WidgetException($"Reading the table took longer than {timeout.TotalSeconds:0} seconds.", "Read fewer rows, add a WHERE, or allow more time in the widget.");
        }
    }

    // The table, and how neurail.table names what was read: a workbook read with no sheet named still has one.
    private async Task<(Table Table, string Key)> ReadFileAsync(DataTableQuery query, int maxRows, CancellationToken cancellationToken)
    {
        var (store, path) = StoreFileReader.Locate(query.Store, query.Path, TableFiles.Extensions, "a CSV or .xlsx file");
        var ontology = await OntologyAsync(query, cancellationToken).ConfigureAwait(false);

        // A thing made from a column is its values: they are looked for in as many rows as a read may take, then capped.
        var isDistinct = query.Thing is { } thing && ontology?.ValuesOf(thing) is not null;
        var file = await tableFiles.ReadAsync(store, path, query.Sheet, isDistinct ? TableLimits.MaxRows : maxRows, cancellationToken).ConfigureAwait(false);

        // Before anything is said about its columns or cells, the ontology must allow the sheet.
        var table = ontology is null
            ? file.ToTable(query.Name)
            : ConfirmedOnly(query, new OntologyQueryRule(ontology, ReferenceSyntax.Store.Reference(store)), file.Key, file.ToTable(query.Name));
        table = isDistinct ? DistinctValues(table, maxRows) : table;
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

        return (table, file.Key);
    }

    // A file read under an ontology keeps only what it confirmed, as a database read selects only confirmed columns:
    // the file or sheet must be a confirmed thing of the store, and its draft or unknown columns are dropped.
    private static Table ConfirmedOnly(DataTableQuery query, OntologyQueryRule rule, string key, Table table)
    {
        var columns = (query.Thing is { } thing ? rule.ReadOf(key, thing)?.Columns : rule.ConfirmedColumns(key)) is { Count: > 0 } confirmed
            ? confirmed
            : throw new WidgetException($"{Named(query, key)} isn't a confirmed thing of the ontology {query.Ontology}, or has no confirmed details.", "Confirm the thing and its details on the Data Map or the Ontologies page first; drafts can't be read.");
        var kept = table.Columns.Select((column, index) => (column, index)).Where(each => columns.Contains(each.column.Name, StringComparer.OrdinalIgnoreCase)).ToList();
        return new Table(
            table.Name,
            [.. kept.Select(each => each.column)],
            [.. table.Rows.Select(row => (IReadOnlyList<object?>)[.. kept.Select(each => row[each.index])])])
        {
            Truncated = table.Truncated,
        };
    }

    private static string Named(DataTableQuery query, string table) => query.Thing is { } thing ? $"{thing} on {table}" : table;

    // Each non-empty value once, in the order read. Blank text is left out here, not in SQL, where <> '' also drops the
    // number 0 on some engines.
    private static Table DistinctValues(Table table, int maxRows)
    {
        var seen = new HashSet<object>();
        var rows = table.Rows.Where(row => row is [{ } value] && !(value is string text && string.IsNullOrWhiteSpace(text)) && seen.Add(value)).ToList();
        return new Table(table.Name, table.Columns, rows.Count > maxRows ? [.. rows.Take(maxRows)] : rows, table.Sources) { Truncated = table.Truncated || rows.Count > maxRows };
    }

    // The table, and the tokens of a query the user wrote under an ontology, so its result is labelled by where its values
    // come from (ResultLabels).
    private async Task<(Table Table, IReadOnlyList<QueryToken>? Tokens)> ReadDatabaseAsync(DataTableQuery query, int maxRows, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var (name, engine, values) = await OpenAsync(
            query.Connection.Name ?? string.Empty, "Create a database credential under Credentials, or pick another one in the widget.", cancellationToken).ConfigureAwait(false);
        var ontology = await OntologyAsync(query, cancellationToken).ConfigureAwait(false);
        var rule = ontology is null ? null : new OntologyQueryRule(ontology, name);
        var sql = Statement(query, engine, rule);
        // Every statement passes QueryGuard in its engine's dialect; an engine without one reads nothing (fail closed).
        var dialect = DialectOf(engine, name);
        var options = new QueryGuardOptions { RowsCapped = true, Rules = rule is null ? [] : [rule] };
        if (QueryGuard.Check(sql, dialect, options).FirstOrDefault(issue => issue.Severity == IssueSeverity.Error) is { } refused)
        {
            throw new WidgetException($"{refused.Code}: {refused.Message}", refused.Recommendation);
        }

        var tokens = rule is not null && !string.IsNullOrWhiteSpace(query.Sql) ? dialect.Analyze(sql).Tokens : null;
        var table = await engine.ReadAsync(values, sql, timeout, files, async command =>
        {
            command.CommandText = sql;
            Bind(command, query.Parameters);
            if (rule is not null && engine.FirstUnconfirmed(command, rule, cancellationToken) is { } unconfirmed)
            {
                throw Unconfirmed(engine, unconfirmed, sql, query.Ontology!);
            }

            return await ReadAsync(command, engine, query.Name ?? query.Table ?? "Query", maxRows, cancellationToken).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
        return (query.Thing is { } thing && ontology?.ValuesOf(thing) is not null ? DistinctValues(table, maxRows) : table, tokens);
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

    // Redaction at the source (spec §5.5b): each column gets its effective label, the stricter of the ontology's label
    // for its detail (or a name that looks personal) and the source's floor, so every text made from the table masks it.
    // With no ontology the columns are tagged by their names and the values read (DEC-108).
    private async Task<Table> LabelAsync(DataTableQuery query, Table table, string? named, IReadOnlyList<QueryToken>? tokens, CancellationToken cancellationToken)
    {
        Dictionary<string, Sensitivity>? labels = null;
        if (!string.IsNullOrWhiteSpace(query.Ontology) && await ontologies.FindAsync(query.Ontology, cancellationToken).ConfigureAwait(false) is { } document)
        {
            var source = query.Connection.IsEmpty ? ReferenceSyntax.Store.Reference(query.Store ?? string.Empty) : query.Connection.Name;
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

    // The ontology a read must stay inside; null when it names none.
    private async Task<OntologyDocument?> OntologyAsync(DataTableQuery query, CancellationToken cancellationToken) =>
        string.IsNullOrWhiteSpace(query.Ontology)
            ? null
            : await ontologies.FindAsync(query.Ontology, cancellationToken).ConfigureAwait(false)
                ?? throw new WidgetException($"This workspace has no ontology named \"{query.Ontology}\".", "Add it on the Ontologies page, or clear the widget's ontology.");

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
    internal async Task<(DatabaseEngine Engine, Table Columns, Table Links)> ReadSchemaAsync(string credential, int maxRows, CancellationToken cancellationToken)
    {
        var (name, engine, values) = await OpenAsync(credential, "Create a database credential under Credentials, or pick another one.", cancellationToken).ConfigureAwait(false);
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
    private async Task<(string Name, DatabaseEngine Engine, CredentialValues Values)> OpenAsync(string name, string advice, CancellationToken cancellationToken)
    {
        var row = await db.Credentials.AsNoTracking().FirstOrDefaultAsync(credential => credential.Name == name, cancellationToken).ConfigureAwait(false)
            ?? throw new WidgetException($"This workspace has no credential named \"{name}\".", advice);
        var (kind, values) = CredentialRows.Open(row, kinds, vault);
        if (kind is not DatabaseCredentialKind databases)
        {
            throw new WidgetException($"\"{name}\" isn't a database credential.", "Pick a credential of the kind Database, or create one under Credentials.");
        }

        return (row.Name, databases.EngineOf(values) ?? throw NoEngine(name, databases), values);
    }

    private static IQueryDialect DialectOf(DatabaseEngine engine, string credential) => engine.Dialect
        ?? throw new WidgetException($"This server can't check queries for {engine.Name}, so it reads nothing from \"{credential}\".", "Ask whoever runs this NeuRail server to add the engine's query dialect.");

    private static WidgetException NoEngine(string name, DatabaseCredentialKind databases) =>
        new($"The credential \"{name}\" has no engine NeuRail knows.", $"Set its engine to {databases.Choices} on the Credentials page.");

    private static async Task<Table> ReadAsync(DbCommand command, DatabaseEngine engine, string name, int maxRows, CancellationToken cancellationToken)
    {
        // Sequential access lets a long value be read in part, so a huge cell never sits in memory whole.
        await using var reader = await command.ExecuteReaderAsync(System.Data.CommandBehavior.SingleResult | System.Data.CommandBehavior.SequentialAccess, cancellationToken).ConfigureAwait(false);
        var names = Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).Cast<string?>().ToList();
        var hints = Enumerable.Range(0, reader.FieldCount).Select(i => engine.ColumnTypeOf(reader.GetDataTypeName(i) ?? string.Empty)).ToList();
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
                cells[i] = await reader.IsDBNullAsync(i, cancellationToken).ConfigureAwait(false) ? null : Cell(engine, reader, i);
            }

            rows.Add(cells);
        }

        return TableBuilder.Build(name, names, hints, rows, truncated);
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
