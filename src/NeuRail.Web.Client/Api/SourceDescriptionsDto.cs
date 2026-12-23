using NeuRail.Core.Data;
using NeuRail.Core.Ontology;

namespace NeuRail.Web.Client.Api;

/// <summary>What is known of one or more tables or files: never a value.</summary>
/// <param name="Document">An ontology with one thing per object, as YAML: what NeuRail found, with what people said about it.</param>
/// <param name="Objects">The objects, in the document's order.</param>
/// <param name="Generated">What NeuRail found by itself, as YAML.</param>
/// <param name="More">How many more tables the query names than are shown.</param>
public sealed record SourceDescriptionsDto(string Document, IReadOnlyList<SourceObjectDto> Objects, string Generated = "", int More = 0);

/// <summary>Saves what a person says about tables or files (R6.8); an unchanged document accepts what the source is now.</summary>
/// <param name="Source">A database credential's name, or <c>$store:Name</c>.</param>
/// <param name="Document">The document opened, changed, at most 512 KB.</param>
/// <param name="Format">Its format.</param>
/// <param name="Objects">The objects it was opened with: 1 to 20, or the one file.</param>
public sealed record SourceDocumentInputDto(string Source, string Document, OntologyFormat Format, IReadOnlyList<OpenedObjectDto> Objects);

/// <summary>An object as it was opened: a save on an older one is refused (409).</summary>
/// <param name="Name">Its name as the source writes it.</param>
/// <param name="Version">The version of its edits.</param>
/// <param name="Described">The hash of its structure.</param>
public sealed record OpenedObjectDto(string Name, int Version, string Described);

/// <summary>A described table or view, file or sheet.</summary>
/// <param name="Thing">Its thing in the document.</param>
/// <param name="Source">Its source: a credential's name, or a store's reference.</param>
/// <param name="Name">Its name as the source writes it.</param>
/// <param name="DescribedAt">When its structure was described (UTC).</param>
/// <param name="ValuesSeen">Whether values were looked at; if not, tags come from names only until a run reads it.</param>
/// <param name="Tags">The columns NeuRail itself tags Confidential, by name, with why.</param>
/// <param name="Change">What changed, when it was just described again.</param>
/// <param name="Version">The version of its edits; 0 for none yet.</param>
/// <param name="Described">The hash of its structure.</param>
/// <param name="Moved">Whether it is read from another place than when someone last saved or accepted it.</param>
/// <param name="Marks">Its edited columns that are another kind since then, or gone.</param>
public sealed record SourceObjectDto(
    string Thing, string Source, string Name, DateTime DescribedAt, bool ValuesSeen, IReadOnlyDictionary<string, SensitivityHintReason> Tags, SourceChangeDto? Change = null,
    int Version = 0, string Described = "", bool Moved = false, IReadOnlyList<ColumnMarkDto>? Marks = null);

/// <summary>An edited column that isn't what it was.</summary>
/// <param name="Column">The column.</param>
/// <param name="IsGone">Whether the source no longer has it.</param>
/// <param name="Was">Its kind before, in words.</param>
/// <param name="Now">Its kind now, in words.</param>
public sealed record ColumnMarkDto(string Column, bool IsGone, string Was, string Now);

/// <summary>What changed in a table or file since it was described before.</summary>
/// <param name="Added">The columns that are new.</param>
/// <param name="Removed">The columns that went away.</param>
/// <param name="Changed">The columns with another type, key or rule.</param>
public sealed record SourceChangeDto(IReadOnlyList<string> Added, IReadOnlyList<string> Removed, IReadOnlyList<string> Changed);
