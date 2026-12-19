namespace NeuRail.Core.Data;

/// <summary>A loaded document: the value type of the <c>documents</c> data type (as a list).</summary>
/// <param name="Name">The source file name, for example <c>sample.md</c>.</param>
/// <param name="Content">The document's text.</param>
public sealed record Document(string Name, string Content);
