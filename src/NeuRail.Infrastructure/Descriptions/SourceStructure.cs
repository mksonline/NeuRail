using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Infrastructure.Ontologies;
using NeuRail.Infrastructure.Tables.Engines;

namespace NeuRail.Infrastructure.Descriptions;

/// <summary>The structure of one table or view, file or sheet, as its source gives it.</summary>
/// <param name="Source">The source: a credential's name, or a store's reference.</param>
/// <param name="Name">The object's name as its source writes it, with its schema or its sheet.</param>
/// <param name="Columns">Its columns in order.</param>
/// <param name="IsFile">Whether it is a file or a sheet: its types come from its rows, so only its names say whether it changed.</param>
internal sealed record SourceStructure(string Source, string Name, IReadOnlyList<DescribedColumn> Columns, bool IsFile)
{
    /// <summary>What its labels are found by.</summary>
    public OntologyTableKey Key { get; } = OntologyTableKey.Of(Source, Name);

    /// <summary>
    /// Which object it is. A database writes a table's name one way, and <c>hr.pay</c> and <c>sales.pay</c> are two; a
    /// file is written many ways, so its key says it.
    /// </summary>
    public string Object => IsFile ? Key.Sheet is { } sheet ? $"{Key.Table}#{sheet}" : Key.Table : Name;

    /// <summary>The hash of the structure: another one means the source changed.</summary>
    public string Fingerprint => Hash(IsFile ? Columns.Select(column => new DescribedColumn(column.Name)) : Columns);

    /// <summary>The tables and views of a database, from its engine's two schema results.</summary>
    /// <param name="credential">The credential's name.</param>
    /// <param name="engine">The engine.</param>
    /// <param name="columns">Its columns, as <see cref="DatabaseSchemaQueries"/> names them.</param>
    /// <param name="keys">Its foreign keys.</param>
    /// <returns>The tables, in the order given.</returns>
    public static IReadOnlyList<SourceStructure> OfDatabase(string credential, DatabaseEngine engine, Table columns, Table keys)
    {
        var targets = Rows(keys).ToLookup(row => (row["table_name"], row["column_name"]), row => row["target_table"]);
        return [.. Rows(columns).GroupBy(row => row["table_name"], StringComparer.Ordinal)
            .Select(table => new SourceStructure(
                credential,
                table.Key,
                [.. table.Take(OntologyLimits.MaxSlots).Select(row => new DescribedColumn(
                    row["column_name"],
                    engine.RangeOf(row["column_type"]),
                    row["pk"] is not ("0" or ""),
                    row["not_null"] is "1" or "True" or "true",
                    targets[(table.Key, row["column_name"])].Order(StringComparer.Ordinal).FirstOrDefault()))],
                IsFile: false))];
    }

    /// <summary>A file or a sheet, typed by the rows read as a Data Table read types them.</summary>
    /// <param name="source">The store's reference.</param>
    /// <param name="name">The file's path, with its sheet.</param>
    /// <param name="table">The rows read.</param>
    /// <returns>The structure.</returns>
    public static SourceStructure OfRows(string source, string name, Table table) =>
        new(source, name, [.. FileOntologyIntrospector.Draft(name, table).Columns.Select(column => new DescribedColumn(column.Name, column.Range))], IsFile: true);

    /// <summary>
    /// The objects a table's name in a database can mean: the one written just so, else each with that name whose schema the
    /// text doesn't rule out.
    /// </summary>
    /// <typeparam name="T">What has a name.</typeparam>
    /// <param name="wanted">The name, as a person writes it.</param>
    /// <param name="objects">The objects.</param>
    /// <param name="name">An object's name as its source writes it.</param>
    /// <returns>The objects; more than one when the name doesn't say which.</returns>
    public static IReadOnlyList<T> Named<T>(string wanted, IEnumerable<T> objects, Func<T, string> name)
    {
        var (schema, table) = Parts(wanted);
        var found = objects.Where(each =>
        {
            var its = Parts(name(each));
            return its.Table == table && (schema is null || its.Schema is null || its.Schema == schema);
        }).ToList();
        var exact = found.Where(each => string.Equals(name(each), wanted.Trim(), StringComparison.Ordinal)).ToList();
        return exact.Count > 0 ? exact : found;
    }

    /// <summary>The draft of an ontology with one thing per object, and the links declared between them.</summary>
    /// <param name="objects">The objects, all of one source.</param>
    /// <returns>The document.</returns>
    public static OntologyDocument Document(IReadOnlyList<SourceStructure> objects)
    {
        var source = objects[0].Source;
        var builder = new OntologyDraftBuilder();
        builder.Add(
            source,
            [.. objects.Select(each => each.ToDraft())],
            [.. objects.SelectMany(each => each.Columns.Where(column => column.Target is not null).Select(column => new DraftLink(each.Name, column.Name, column.Target!)))]);
        return builder.Build(source.TrimStart('$').Replace(':', '-'));
    }

    /// <summary>The object as a draft ontology takes it: a key of one column is what identifies a row.</summary>
    /// <returns>The table.</returns>
    public DraftTable ToDraft() => new(
        Name, [.. Columns.Select(column => new DraftColumn(column.Name, column.Range, column.Key && Columns.Count(other => other.Key) == 1, column.Required))]);

    /// <summary>A column's kind in words.</summary>
    /// <param name="range">The kind; <see langword="null"/> for text.</param>
    /// <returns>The words.</returns>
    public static string KindName(string? range) => range switch
    {
        null or "string" => "text",
        "integer" => "a whole number",
        "decimal" or "float" or "double" => "a number",
        "boolean" => "yes or no",
        "date" => "a date",
        "datetime" => "a date and time",
        _ => range,
    };

    /// <summary>The hash of the column names a whole read gave.</summary>
    /// <param name="table">The rows read.</param>
    /// <returns>The hash.</returns>
    public static string HashOf(Table table)
    {
        ArgumentNullException.ThrowIfNull(table);
        return Hash(table.Columns.Select(column => new DescribedColumn(column.Name)));
    }

    /// <summary>Rows of a schema result by column name.</summary>
    /// <param name="table">The result.</param>
    /// <returns>The rows as text.</returns>
    internal static IEnumerable<Dictionary<string, string>> Rows(Table table) =>
        table.Rows.Select(row => table.Columns.Select((column, i) => (column.Name, Value: Convert.ToString(row[i], CultureInfo.InvariantCulture) ?? string.Empty))
            .ToDictionary(cell => cell.Name, cell => cell.Value, StringComparer.OrdinalIgnoreCase));

    private static string Hash(IEnumerable<DescribedColumn> columns) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(DescribedColumn.Write(columns))));

    /// <summary>Whether a table's name is written with its schema.</summary>
    /// <param name="name">The name.</param>
    /// <returns><see langword="true"/> when it is.</returns>
    public static bool HasSchema(string name) => Parts(name).Schema is not null;

    private static (string? Schema, string Table) Parts(string name)
    {
        var parts = name.Split('.').Select(part => OntologyTableKey.Fold(part.Trim().Trim('[', ']', '"', '`'))).ToList();
        return (parts.Count > 1 ? parts[^2] : null, parts[^1]);
    }
}
