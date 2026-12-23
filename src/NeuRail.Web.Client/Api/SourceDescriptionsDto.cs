using NeuRail.Core.Data;

namespace NeuRail.Web.Client.Api;

/// <summary>What NeuRail knows by itself of one or more tables or files: never a value.</summary>
/// <param name="Document">An ontology of drafts with one thing per object, as YAML.</param>
/// <param name="Objects">The objects, in the document's order.</param>
public sealed record SourceDescriptionsDto(string Document, IReadOnlyList<SourceObjectDto> Objects);

/// <summary>A described table or view, file or sheet.</summary>
/// <param name="Thing">Its thing in the document.</param>
/// <param name="Source">Its source: a credential's name, or a store's reference.</param>
/// <param name="Name">Its name as the source writes it.</param>
/// <param name="DescribedAt">When its structure was described (UTC).</param>
/// <param name="ValuesSeen">Whether values were looked at; if not, tags come from names only until a run reads it.</param>
/// <param name="Tags">Its Confidential columns, by name, with why.</param>
/// <param name="Change">What changed, when it was just described again.</param>
public sealed record SourceObjectDto(
    string Thing, string Source, string Name, DateTime DescribedAt, bool ValuesSeen, IReadOnlyDictionary<string, SensitivityHintReason> Tags, SourceChangeDto? Change = null);

/// <summary>What changed in a table or file since it was described before.</summary>
/// <param name="Added">The columns that are new.</param>
/// <param name="Removed">The columns that went away.</param>
/// <param name="Changed">The columns with another type, key or rule.</param>
public sealed record SourceChangeDto(IReadOnlyList<string> Added, IReadOnlyList<string> Removed, IReadOnlyList<string> Changed);
