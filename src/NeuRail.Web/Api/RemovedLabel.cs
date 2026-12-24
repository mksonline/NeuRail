using System.Text.Json;
using NeuRail.Core.Ontology;
using NeuRail.Infrastructure.Data;

namespace NeuRail.Web.Api;

/// <summary>A Confidential column whose detail a save removed, so it can't come back lower without a reason (R6.11).</summary>
/// <param name="Source">The source its thing named; <see langword="null"/> when the thing had no table.</param>
/// <param name="Table">The table its thing named, or the thing itself when it had none.</param>
/// <param name="Column">The column.</param>
/// <param name="Name">The detail, as "Thing.detail"; <see langword="null"/> while a detail of that name is there.</param>
internal sealed record RemovedLabel(string? Source, string Table, string Column, string? Name)
{
    /// <summary>The most kept, newest first: twice as many as an ontology has details.</summary>
    public const int Max = OntologyLimits.MaxSlots * 2;

    // The most characters they take, so long names can't fill the database.
    private const int MaxLength = 1_000_000;

    /// <summary>The table, as labels are found by.</summary>
    public OntologyTableKey Home => Source is null ? OntologyTableKey.Nowhere(Table) : OntologyTableKey.Of(Source, Table);

    /// <summary>The label of a detail.</summary>
    /// <param name="document">The document it is in.</param>
    /// <param name="column">Its column.</param>
    /// <param name="detail">The detail.</param>
    /// <returns>The label.</returns>
    public static RemovedLabel Of(OntologyDocument document, OntologyColumn column, OntologyColumnDetail detail)
    {
        var home = document.HomeOf(detail.Thing);
        return new RemovedLabel(home?.Source, home?.Table ?? detail.Thing, column.Column, $"{detail.Thing}.{detail.Detail}");
    }

    /// <summary>Reads what <see cref="OntologyRecord.RemovedLabels"/> holds.</summary>
    /// <param name="json">The text.</param>
    /// <returns>The labels, newest first.</returns>
    public static IReadOnlyList<RemovedLabel> Read(string? json) => json is null ? [] : JsonSerializer.Deserialize<List<RemovedLabel>>(json) ?? [];

    /// <summary>Writes them for <see cref="OntologyRecord.RemovedLabels"/>, the newest that fit.</summary>
    /// <param name="labels">The labels, newest first.</param>
    /// <returns>The text; <see langword="null"/> for none.</returns>
    public static string? Write(IEnumerable<RemovedLabel> labels)
    {
        var left = MaxLength;
        var kept = labels.Where(each => Fits(each.Source) && Fits(each.Table) && Fits(each.Column) && Fits(each.Name))
            .Take(Max)
            .TakeWhile(each => (left -= (each.Source?.Length ?? 0) + each.Table.Length + each.Column.Length + (each.Name?.Length ?? 0)) >= 0)
            .ToList();
        return kept.Count == 0 ? null : JsonSerializer.Serialize(kept);
    }

    // A longer name can't be a table or a column that is read.
    private static bool Fits(string? text) => text is null || text.Length <= SourceDescription.MaxNameLength;
}
