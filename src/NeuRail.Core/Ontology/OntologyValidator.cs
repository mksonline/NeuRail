using NeuRail.Core.Ontology.Rules;
using NeuRail.Core.Validation;

namespace NeuRail.Core.Ontology;

/// <summary>
/// Checks ontology documents (R2.19, spec §5.5) with the same code in the browser, on every change, and on the server,
/// on save and run: layer 1 (syntax, FCH70xx) while reading, then layer 2 (references, FCH71xx) and layer 3
/// (contradictions, FCH72xx) through <see cref="IOntologyRule"/>s, built-in and added. Layer 4 (real data, FCH73xx)
/// reads samples and runs on the server through <c>IOntologySampleChecker</c>. At most
/// <see cref="OntologyLimits.MaxIssues"/> issues are listed.
/// </summary>
public sealed class OntologyValidator
{
    private static readonly IOntologyRule[] BuiltIn = [new SafetyRule(), new ReferenceRule(), new ContradictionRule(), new SensitivityRule()];

    /// <summary>Creates a validator with the built-in rules and more.</summary>
    /// <param name="rules">Rules to run after the built-in ones, such as a package's.</param>
    public OntologyValidator(IEnumerable<IOntologyRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        Rules = [.. BuiltIn, .. rules];
    }

    /// <summary>The validator with the built-in rules only.</summary>
    public static OntologyValidator Default { get; } = new([]);

    /// <summary>The rules, built-in first.</summary>
    public IReadOnlyList<IOntologyRule> Rules { get; }

    /// <summary>Checks a document.</summary>
    /// <param name="document">The document.</param>
    /// <param name="context">What the rules may know beyond the document; <see cref="OntologyValidationContext.Empty"/> when <see langword="null"/>.</param>
    /// <returns>The problems, errors first, at most <see cref="OntologyLimits.MaxIssues"/> plus one that says more were left out.</returns>
    public IReadOnlyList<ValidationIssue> Validate(OntologyDocument document, OntologyValidationContext? context = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        return Cap(Issues(document, context));
    }

    // Rules look at every detail of every thing, so an ontology with too many, which can't be saved, gets only what
    // must always be said: what makes it unsafe, and its lowered labels.
    private IEnumerable<ValidationIssue> Issues(OntologyDocument document, OntologyValidationContext? context)
    {
        var rules = SafetyRule.IsTooWide(document) ? Rules.Where(rule => rule is SafetyRule or SensitivityRule) : Rules;
        return rules.SelectMany(rule => rule.Check(document, context ?? OntologyValidationContext.Empty));
    }

    /// <summary>Reads and checks a document, placing every issue at its line and column.</summary>
    /// <param name="text">The text.</param>
    /// <param name="format">Its format.</param>
    /// <param name="context">What the rules may know beyond the document.</param>
    /// <returns>The document (when it could be read), every issue of every layer, and the positions.</returns>
    public OntologyReadResult Check(string text, OntologyFormat format, OntologyValidationContext? context = null)
    {
        var read = OntologySerializer.Read(text, format);
        if (read.Document is null)
        {
            return read;
        }

        var issues = read.Issues.Concat(Issues(read.Document, context).Select(issue => issue.Line is null && read.Positions.Find(issue.Path) is { } span
            ? issue with { Line = span.Line, Column = span.Column }
            : issue));
        return read with { Issues = Cap(issues) };
    }

    private static List<ValidationIssue> Cap(IEnumerable<ValidationIssue> issues)
    {
        var all = issues.OrderBy(issue => issue.Severity == IssueSeverity.Error ? 0 : issue.Severity == IssueSeverity.Warning ? 1 : 2)
            .ToList();
        if (all.Count <= OntologyLimits.MaxIssues)
        {
            return all;
        }

        var listed = all.Take(OntologyLimits.MaxIssues).ToList();
        listed.Add(ValidationIssue.Info(
            IssueCodes.OntologyTooLarge,
            $"Only the first {OntologyLimits.MaxIssues} of {all.Count:N0} issues are listed.",
            "Fix these first; the rest show once there are fewer."));
        return listed;
    }
}
