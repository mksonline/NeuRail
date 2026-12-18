using NeuRail.Core.Validation;

namespace NeuRail.Core.Ontology;

/// <summary>
/// One check of an ontology document for <see cref="OntologyValidator"/> (R2.19, spec §5.5): the built-in rules cover
/// references (FCH71xx) and contradictions (FCH72xx), and a package can add its own. A rule is stateless, runs in the
/// browser on every change and on the server on save, so it must be fast and must not reach a network or a database.
/// </summary>
public interface IOntologyRule
{
    /// <summary>Checks a document.</summary>
    /// <param name="document">The document.</param>
    /// <param name="context">What the rule may know beyond the document: imports, sources, the suggested baseline.</param>
    /// <returns>The problems found, each with its <see cref="ValidationIssue.Path"/> in the document.</returns>
    IEnumerable<ValidationIssue> Check(OntologyDocument document, OntologyValidationContext context);
}

/// <summary>What a check may know beyond the document itself.</summary>
public sealed record OntologyValidationContext
{
    /// <summary>A context that knows nothing beyond the document: imports and sources aren't checked.</summary>
    public static OntologyValidationContext Empty { get; } = new();

    /// <summary>
    /// Finds another workspace ontology by name, for <c>imports</c>; <see langword="null"/> when imports can't be
    /// looked up (then only their spelling is checked).
    /// </summary>
    public Func<string, OntologyDocument?>? ResolveImport { get; init; }

    /// <summary>
    /// The sources the workspace has, as <c>neurail.source</c> names them (database credential names and
    /// <c>$store:Name</c>); <see langword="null"/> when unknown.
    /// </summary>
    public IReadOnlySet<string>? Sources { get; init; }

    /// <summary>
    /// What NeuRail last found in the sources (the suggested baseline), for the tables and columns each source has;
    /// <see langword="null"/> when nothing was found yet.
    /// </summary>
    public OntologyDocument? Suggested { get; init; }
}
