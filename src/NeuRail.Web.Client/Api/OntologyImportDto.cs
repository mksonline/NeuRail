namespace NeuRail.Web.Client.Api;

/// <summary>Imports an ontology from a YAML or JSON file as a new ontology.</summary>
/// <param name="FileName">The file's name; <c>.yaml</c>, <c>.yml</c> or <c>.json</c> picks the format.</param>
/// <param name="Content">The file's text, at most 512 KB.</param>
/// <param name="Name">The new ontology's name; empty for the document's own name, or the file's.</param>
/// <param name="Reason">Why columns the file labels below what NeuRail found may be shown, when it does; kept in the audit log.</param>
public sealed record OntologyImportDto(string FileName, string Content, string? Name = null, string? Reason = null);
