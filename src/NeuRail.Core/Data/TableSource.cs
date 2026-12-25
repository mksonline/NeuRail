namespace NeuRail.Core.Data;

/// <summary>
/// What to query, without the rows (C3): a Data Table's source by name, the table or file in it, and the ontology that
/// describes it. A Data Map reads it to know which sources it describes; Chat (M11.2d) reads it to send a question's own
/// query. It never holds a connection string, a credential or a row.
/// <para>
/// It is also what a link opens (R9.1): a widget linked to it may read this table, file or sheet, or this
/// <see cref="Query"/>'s result, and nothing else of the source.
/// </para>
/// </summary>
/// <param name="Source">
/// The source as <c>neurail.source</c> names it: a database credential's name, or <c>$store:Name</c> for a file.
/// </param>
/// <param name="Table">The table, view or file path inside the source, with its sheet for a workbook (<see cref="SheetPath"/>); <see langword="null"/> for a query.</param>
/// <param name="Ontology">The ontology's name, without <c>$onto:</c>, or <see langword="null"/>.</param>
public sealed record TableSource(string Source, string? Table = null, string? Ontology = null)
{
    /// <summary>
    /// Gets the source's sensitivity floor (spec §5.5b), so Chat reads it as the Data Table would; <see langword="null"/>
    /// for none.
    /// </summary>
    public Sensitivity? Floor { get; init; }

    /// <summary>
    /// The read-only statement a Data Table reads in place of a table, with the values the engine bound to its fills;
    /// <see langword="null"/> when it reads a table or a file. A widget linked to it reads this statement's result and
    /// nothing else of the source (Iteration 9, Q3).
    /// </summary>
    public Widgets.QueryText? Query { get; init; }

    /// <summary>Whether the source is a file in a document store rather than a database.</summary>
    public bool IsFile => Source.StartsWith(References.ReferenceSyntax.Store.Prefix, StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc />
    public override string ToString() => Table is not null ? $"{Table} in {Source}" : Query is null ? Source : $"a query on {Source}";
}
