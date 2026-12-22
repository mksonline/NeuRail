using NeuRail.Core.Data;
using NeuRail.Core.Validation;

namespace NeuRail.Core.Ontology;

/// <summary>
/// Checks an ontology against real data (spec §5.5 layer 4): reads at most <see cref="MaxRows"/> rows of each thing's
/// table, measures how many of a link's values find their target, and reports rules the sample breaks
/// (FCH7301–FCH7399). It also gives Peek its few sample rows, with Confidential details masked at the source. It never
/// blocks typing: the editor asks for it on demand and on save. Implementations live in Infrastructure.
/// </summary>
public interface IOntologySampleChecker
{
    /// <summary>The most rows read from one table.</summary>
    const int MaxRows = 1_000;

    /// <summary>The most rows Peek shows.</summary>
    const int PeekRows = 3;

    /// <summary>Checks the things and links that have a source and a table.</summary>
    /// <param name="document">The ontology, as the editor holds it (saved or not).</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    /// <returns>The links' matches and the problems found.</returns>
    Task<OntologySampleReport> CheckAsync(OntologyDocument document, CancellationToken cancellationToken);

    /// <summary>Reads up to <see cref="PeekRows"/> rows of one thing, its details as columns, Confidential ones masked.</summary>
    /// <param name="document">The ontology.</param>
    /// <param name="thing">The thing (class) to show.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The sample.</returns>
    /// <exception cref="Widgets.WidgetException">The thing has no source or table, or the source can't be read.</exception>
    Task<OntologyPeek> PeekAsync(OntologyDocument document, string thing, CancellationToken cancellationToken);
}

/// <summary>What a sample check found (<see cref="IOntologySampleChecker.CheckAsync"/>).</summary>
/// <param name="Links">Each checked link's match.</param>
/// <param name="Issues">The rules the sample breaks, and sources that couldn't be read (warnings: data never blocks typing).</param>
public sealed record OntologySampleReport(IReadOnlyList<OntologyLinkMatch> Links, IReadOnlyList<ValidationIssue> Issues)
{
    /// <summary>For each thing made from a column, how many different values the rows read hold.</summary>
    public IReadOnlyList<OntologyValueCount> Values { get; init; } = [];
}

/// <summary>How many of a thing made from a column there are, in the rows read.</summary>
/// <param name="Thing">The thing, such as <c>Designation</c>.</param>
/// <param name="Column">The column it is made from.</param>
/// <param name="Distinct">The different, non-empty values.</param>
/// <param name="Capped">Whether the read stopped at <see cref="IOntologySampleChecker.MaxRows"/> rows, so there may be more.</param>
public sealed record OntologyValueCount(string Thing, string Column, int Distinct, bool Capped);

/// <summary>How well one link lines up on a sample: the share of the thing's values that find their target.</summary>
/// <param name="Thing">The thing that holds the link, such as <c>Invoice</c>.</param>
/// <param name="Link">The link (slot), such as <c>customer</c>.</param>
/// <param name="Target">The thing it points to, such as <c>Customer</c>.</param>
/// <param name="Checked">The non-empty values checked.</param>
/// <param name="Matched">How many of them found their target.</param>
/// <param name="Pair">One matched pair to show: the value and the target's row as name and value, masked as Peek masks.</param>
public sealed record OntologyLinkMatch(string Thing, string Link, string Target, int Checked, int Matched, IReadOnlyList<OntologyPeekCell>? Pair = null)
{
    /// <summary>Gets the share matched, from 0 to 1; 0 when nothing was checked.</summary>
    public double Ratio => Checked == 0 ? 0 : (double)Matched / Checked;

    /// <summary>The rows with no value for the link, such as an employee with no manager.</summary>
    public int Empty { get; init; }

    /// <summary>Whether it can't fail to match: the target is made from the very column the link reads.</summary>
    public bool Always { get; init; }
}

/// <summary>A few sample rows of one thing (<see cref="IOntologySampleChecker.PeekAsync"/>).</summary>
/// <param name="Thing">The thing.</param>
/// <param name="Rows">The rows, each its cells in the thing's detail order.</param>
public sealed record OntologyPeek(string Thing, IReadOnlyList<IReadOnlyList<OntologyPeekCell>> Rows);

/// <summary>One shown value of a detail.</summary>
/// <param name="Detail">The detail (slot) name.</param>
/// <param name="Value">The value as text, <c>••••</c> when masked, or <see langword="null"/> when empty.</param>
/// <param name="Sensitivity">The detail's label: <see cref="Sensitivity.Confidential"/> values are always masked.</param>
public sealed record OntologyPeekCell(string Detail, string? Value, Sensitivity Sensitivity = Sensitivity.Internal)
{
    /// <summary>What a masked value shows.</summary>
    public const string Mask = SensitivityHints.Mask;

    /// <summary>Gets whether the value is hidden.</summary>
    public bool IsMasked => Sensitivity == Sensitivity.Confidential;
}
