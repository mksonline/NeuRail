namespace NeuRail.Core.Ontology;

/// <summary>
/// Drafts the part of an ontology that describes one source (spec §5.2 level 1, Discovered): its tables, keys and
/// foreign keys, or a file's columns and types. Every class and link it drafts is marked <c>neurail.status: draft</c>;
/// what it returns becomes the ontology's suggested baseline, kept apart from the user's document. Implementations live
/// in Infrastructure (SQLite, SQL Server, CSV and Excel) and read with their own fixed queries, never a user's.
/// </summary>
public interface IOntologyIntrospector
{
    /// <summary>Whether this introspector reads a kind of source.</summary>
    /// <param name="source">The source.</param>
    /// <returns><see langword="true"/> when <see cref="DraftAsync"/> can read it.</returns>
    bool CanDraft(OntologySource source);

    /// <summary>Drafts a source's things, details and links.</summary>
    /// <param name="source">The source.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>A document with the source's classes and slots, all drafts.</returns>
    /// <exception cref="Widgets.WidgetException">The source can't be reached or read; the message says why in plain words.</exception>
    Task<OntologyDocument> DraftAsync(OntologySource source, CancellationToken cancellationToken);
}

/// <summary>What a source is.</summary>
public enum OntologySourceKind
{
    /// <summary>A database through a database credential (SQLite or SQL Server).</summary>
    Database,

    /// <summary>A CSV or Excel file in a document store.</summary>
    File,

    /// <summary>
    /// Documents in a document store (a folder, or a file that isn't a table): drafted with a model's help from a small,
    /// redacted sample, or as one card for the store without a model.
    /// </summary>
    Documents,
}

/// <summary>A source to draft (<see cref="IOntologyIntrospector"/>).</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Name">
/// The source as <c>neurail.source</c> names it: a database credential's name, or <c>$store:Name</c> for a file.
/// </param>
/// <param name="Path">For a file, its path inside the store.</param>
public sealed record OntologySource(OntologySourceKind Kind, string Name, string? Path = null);
