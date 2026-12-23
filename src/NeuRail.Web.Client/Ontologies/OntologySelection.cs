using NeuRail.Core.Ontology;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>What kind of part is selected.</summary>
public enum OntologySelectionKind
{
    /// <summary>Nothing: the panel is about the whole ontology.</summary>
    None,

    /// <summary>A thing.</summary>
    Thing,

    /// <summary>A link of a thing.</summary>
    Link,

    /// <summary>That a thing is a kind of another (<c>is_a</c>), which only the text edits.</summary>
    IsA,
}

/// <summary>What the panel is about: the whole ontology, a thing or a link.</summary>
/// <param name="Kind">The kind of part.</param>
/// <param name="Thing">The thing, or the one that holds the link.</param>
/// <param name="Link">The link.</param>
public sealed record OntologySelection(OntologySelectionKind Kind, string? Thing, string? Link)
{
    /// <summary>Nothing selected: the whole ontology.</summary>
    public static OntologySelection Whole { get; } = new(OntologySelectionKind.None, null, null);

    /// <summary>A thing.</summary>
    /// <param name="thing">Its name.</param>
    /// <returns>The selection.</returns>
    public static OntologySelection OfThing(string thing) => new(OntologySelectionKind.Thing, thing, null);

    /// <summary>A link.</summary>
    /// <param name="thing">The thing that holds it.</param>
    /// <param name="link">The link.</param>
    /// <returns>The selection.</returns>
    public static OntologySelection OfLink(string thing, string link) => new(OntologySelectionKind.Link, thing, link);

    /// <summary>That a thing is a kind of another.</summary>
    /// <param name="thing">The thing with the <c>is_a</c>.</param>
    /// <returns>The selection.</returns>
    public static OntologySelection OfKind(string thing) => new(OntologySelectionKind.IsA, thing, null);

    /// <summary>Whether a problem at a path is about this selection; everything is about the whole ontology.</summary>
    /// <param name="issuePath">The problem's path.</param>
    /// <param name="document">The document.</param>
    /// <returns><see langword="true"/> when the panel shows it.</returns>
    public bool Holds(string? issuePath, OntologyDocument document) => Kind == OntologySelectionKind.None || new OntologyParts(document).At(issuePath).Contains(this);

    /// <summary>Whether the document still has what is selected.</summary>
    /// <param name="document">The document.</param>
    /// <returns><see langword="true"/> when it does.</returns>
    public bool IsIn(OntologyDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return Kind == OntologySelectionKind.None
            || (document.Classes.TryGetValue(Thing!, out var found)
                && (Kind != OntologySelectionKind.IsA || found.IsA is not null)
                && (Link is null || (document.SlotNamesOf(Thing!).Contains(Link, StringComparer.Ordinal) && document.SlotOf(Thing!, Link) is { } slot && document.IsLink(slot))));
    }
}
