namespace NeuRail.Core.Ontology;

/// <summary>
/// Where a thing lives (<see cref="OntologyDocument.HomeOf"/>), compared without case. Several things may share a table;
/// a thing made from a column never has the same home as the thing its table's rows are.
/// </summary>
/// <param name="Source">The source, as <c>neurail.source</c> names it.</param>
/// <param name="Table">The table, file or sheet, as <c>neurail.table</c> names it.</param>
/// <param name="Column">The column the thing is made from; <see langword="null"/> when it is the table's rows.</param>
public readonly record struct OntologyHome(string Source, string Table, string? Column)
{
    /// <summary>Whether two homes are the same place.</summary>
    /// <param name="other">The other home.</param>
    /// <returns><see langword="true"/> when source, table and column match, case ignored.</returns>
    public bool Equals(OntologyHome other) => Same(Source, other.Source) && Same(Table, other.Table) && Same(Column, other.Column);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Hash(Source), Hash(Table), Hash(Column));

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static int Hash(string? text) => text is null ? 0 : StringComparer.OrdinalIgnoreCase.GetHashCode(text);
}
