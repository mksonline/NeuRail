namespace NeuRail.Core.Data;

/// <summary>A model's answer with the passages it is based on, numbered as the text cites them: <c>[1]</c>, <c>[2]</c>.</summary>
/// <param name="Text">The answer.</param>
/// <param name="Citations">The sources, in the order of their numbers; empty when the answer cites none.</param>
public sealed record Answer(string Text, IReadOnlyList<Citation> Citations)
{
    /// <summary>The answer followed by its sources, one per line; the form an Answer takes when linked to a text input.</summary>
    /// <returns>The text.</returns>
    public override string ToString() => Citations.Count == 0
        ? Text
        : Text + "\n\nSources:\n" + string.Join("\n", Citations.Select(citation => $"[{citation.Number}] {citation.Source}"));
}

/// <summary>A passage an answer cites.</summary>
/// <param name="Number">The number the answer cites it by, from 1.</param>
/// <param name="Store">The store's name.</param>
/// <param name="Path">The file inside the store.</param>
/// <param name="Location">Where in the file, such as <c>Page 3</c>, <c>Slide 4</c> or <c>Rows 10–20</c>; <see langword="null"/> when unknown.</param>
/// <param name="Passage">The passage's text.</param>
public sealed record Citation(int Number, string Store, string Path, string? Location, string Passage)
{
    /// <summary>The file and the place in it, for people: <c>Contracts/acme.pdf, Page 3</c>.</summary>
    public string Source => Store + "/" + Path + (Location is null ? string.Empty : ", " + Location);
}
