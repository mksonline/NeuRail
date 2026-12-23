namespace NeuRail.Core.Ontology;

/// <summary>
/// The <c>neurail.*</c> annotations that say where a thing or detail lives in a source and what state it is in (spec
/// §5.4). LinkML has no physical mapping, so NeuRail keeps it in namespaced annotations. An annotation never holds a
/// connection string, a credential or a secret: a value that looks like one is an error (FCH7109).
/// </summary>
public static class OntologyAnnotations
{
    /// <summary>The source by name: a Data Table connection (a database credential's name) or <c>$store:Name</c>.</summary>
    public const string Source = "neurail.source";

    /// <summary>The table, view, sheet or file the thing lives in, such as <c>dbo.orders</c> or <c>invoices.csv</c>.</summary>
    public const string Table = "neurail.table";

    /// <summary>The column a detail lives in, when it isn't the detail's own name.</summary>
    public const string Column = "neurail.column";

    /// <summary>
    /// On a class: the column of <see cref="Table"/> the thing is made from, such as <c>Designation</c>. There is one of
    /// the thing per distinct, non-empty value of it. Such a thing has one detail, which reads that column and is its ID.
    /// </summary>
    public const string ValuesOf = "neurail.values_of";

    /// <summary>The node label of a thing in a graph source.</summary>
    public const string Label = "neurail.label";

    /// <summary>A document field or JSON path.</summary>
    public const string Path = "neurail.path";

    /// <summary>The state: <see cref="Draft"/> (NeuRail suggested it) or <see cref="Confirmed"/>.</summary>
    public const string Status = "neurail.status";

    /// <summary>The last measured share of a link's values that match, such as <c>0.97</c>.</summary>
    public const string Match = "neurail.match";

    /// <summary>The detail's label: <c>public</c>, <c>internal</c> or <c>confidential</c>.</summary>
    public const string Sensitivity = "neurail.sensitivity";

    /// <summary>
    /// <c>neurail.sensitivity_override</c>: a map written when a user lowers a detail's label (spec §5.5b), with
    /// <c>from</c> (the label before) and <c>reason</c> (why). While it stands, Check shows FCH7601, which can't be
    /// suppressed; without a reason it is FCH7602.
    /// </summary>
    public const string SensitivityOverride = "neurail.sensitivity_override";

    /// <summary>A <see cref="Status"/>: NeuRail suggested it and nobody confirmed it yet.</summary>
    public const string Draft = "draft";

    /// <summary>A <see cref="Status"/>: a user confirmed it.</summary>
    public const string Confirmed = "confirmed";

    /// <summary>The text of an annotation.</summary>
    /// <param name="annotations">The annotations.</param>
    /// <param name="key">The annotation.</param>
    /// <returns>Its text, or <see langword="null"/> when it is absent or not text.</returns>
    public static string? Text(OntologyMap<OntologyValue> annotations, string key)
    {
        ArgumentNullException.ThrowIfNull(annotations);
        return annotations.Find(key) is { IsScalar: true } value ? value.Text : null;
    }

    /// <summary>Annotations with one set, or removed when <paramref name="value"/> is <see langword="null"/>.</summary>
    /// <param name="annotations">The annotations.</param>
    /// <param name="key">The annotation.</param>
    /// <param name="value">Its text.</param>
    /// <returns>The new annotations.</returns>
    public static OntologyMap<OntologyValue> Set(OntologyMap<OntologyValue> annotations, string key, string? value)
    {
        ArgumentNullException.ThrowIfNull(annotations);
        return value is null ? annotations.Remove(key) : annotations.SetItem(key, OntologyValue.Of(value));
    }

    /// <summary>Whether a status means confirmed.</summary>
    /// <param name="status">The <see cref="Status"/> text, or <see langword="null"/> when absent.</param>
    /// <param name="whenAbsent">What no status means.</param>
    /// <returns><see langword="true"/> when confirmed.</returns>
    internal static bool IsConfirmed(string? status, bool whenAbsent) =>
        status is null ? whenAbsent : string.Equals(status, Confirmed, StringComparison.OrdinalIgnoreCase);
}
