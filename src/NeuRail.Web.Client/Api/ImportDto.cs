namespace NeuRail.Web.Client.Api;

/// <summary>A project file to import as a new project (R1.32).</summary>
/// <param name="Text">The file's text.</param>
/// <param name="ImportAnyway">Import even though the report has warnings; errors always block.</param>
public sealed record ImportDto(string Text, bool ImportAnyway = false);
