using NeuRail.Core.References;

namespace NeuRail.Core.Ontology;

/// <summary>
/// A reference to a workspace ontology by name, <c>$onto:Name</c> (R2.20, DEC-069), as a widget's ontology field holds
/// it. The name follows <see cref="ReferenceNames"/>, like every other reference.
/// </summary>
/// <param name="Name">The ontology's name, without <c>$onto:</c>.</param>
public sealed record OntologyReference(string Name)
{
    /// <summary>Reads a field that holds one ontology reference and nothing else (spaces around it are ignored).</summary>
    /// <param name="text">The field's text.</param>
    /// <param name="reference">The reference, when the text is one.</param>
    /// <returns><see langword="true"/> when the text is exactly one valid <c>$onto:</c> reference.</returns>
    public static bool TryParse(string? text, out OntologyReference? reference)
    {
        reference = ReferenceSyntax.Ontology.Tokenize(text?.Trim() ?? string.Empty) is [{ Kind: ReferenceTokenKind.Reference, Name: { } name }]
            ? new OntologyReference(name)
            : null;
        return reference is not null;
    }

    /// <inheritdoc />
    public override string ToString() => ReferenceSyntax.Ontology.Reference(Name);
}
