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

    /// <summary>The fewest rows of a table that say enough to suggest anything (<see cref="OntologySampleReport.Suggestions"/>).</summary>
    const int MinRowsToSuggest = 20;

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

    /// <summary>What the values suggest and the ontology doesn't say yet, best first. Counts only, never a value.</summary>
    public IReadOnlyList<OntologySuggestion> Suggestions { get; init; } = [];

    /// <summary>The things whose table has too few rows to suggest anything (<see cref="IOntologySampleChecker.MinRowsToSuggest"/>).</summary>
    public IReadOnlyList<string> TooFewRows { get; init; } = [];
}

/// <summary>What a suggestion from the values proposes.</summary>
public enum OntologySuggestionKind
{
    /// <summary>A detail that is different on every row: the thing's ID.</summary>
    Identifier,

    /// <summary>A detail with a few values that repeat: a thing of its own.</summary>
    ThingFromColumn,

    /// <summary>A detail whose values are another row's ID: a link.</summary>
    Link,
}

/// <summary>
/// Something the values of a sample suggest (<see cref="IOntologySampleChecker.CheckAsync"/>). It names things and details of
/// the ontology and carries counts, never a value; a Confidential detail is never in one. It isn't part of the ontology
/// until somebody accepts it.
/// </summary>
/// <param name="Kind">What it proposes.</param>
/// <param name="Thing">The thing that has the detail.</param>
/// <param name="Detail">The detail.</param>
/// <param name="Target">For a link, the thing it would point to; otherwise <see langword="null"/>.</param>
/// <param name="Checked">The non-empty values looked at.</param>
/// <param name="Distinct">How many of them are different.</param>
/// <param name="Matched">For a link, how many are an ID of the target; otherwise 0.</param>
public sealed record OntologySuggestion(OntologySuggestionKind Kind, string Thing, string Detail, string? Target, int Checked, int Distinct, int Matched)
{
    /// <summary>For a link, the target's detail that must become its ID with it; <see langword="null"/> when the target has one.</summary>
    public string? NeedsIdentifier { get; init; }

    /// <summary>Gets the text that names the suggestion, such as <c>link:Employee.MgrID&gt;Employee</c>: a dismissed one is remembered by it.</summary>
    public string Key => Kind switch
    {
        OntologySuggestionKind.Identifier => $"id:{Thing}.{Detail}",
        OntologySuggestionKind.ThingFromColumn => $"thing:{Thing}.{Detail}",
        _ => $"link:{Thing}.{Detail}>{Target}",
    };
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
