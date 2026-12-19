namespace NeuRail.Web.Client.Api;

/// <summary>Asks a helper model to rewrite a sentence as Data Map commands (edit by typing, spec §5.3a).</summary>
/// <param name="Text">The sentence, at most 500 characters.</param>
/// <param name="Assistant">The assistant whose model rewrites it.</param>
/// <param name="Things">The map's thing names, at most 100.</param>
public sealed record OntologyInterpretDto(string Text, string Assistant, IReadOnlyList<string>? Things = null);

/// <summary>The commands a helper model proposed; the browser keeps only those its fixed grammar reads.</summary>
/// <param name="Lines">The lines, at most 10.</param>
public sealed record OntologyInterpretResultDto(IReadOnlyList<string> Lines);
