namespace NeuRail.Core.Services;

/// <summary>
/// Reads a Word storyboard (DEC-085, spec "Parsing rules"): its paragraphs as lines, list items as <c>- </c> bullets
/// (indented for a second level), headings and bold ignored, and each pasted picture with its caption as its short name.
/// Implemented in Infrastructure with the Open XML SDK.
/// </summary>
public interface IStoryboardFileReader
{
    /// <summary>The file extensions it reads (<c>.docx</c>).</summary>
    IReadOnlyList<string> Extensions { get; }

    /// <summary>Reads a storyboard file.</summary>
    /// <param name="content">The file's bytes.</param>
    /// <param name="fileName">The file's name.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The storyboard's text and pictures.</returns>
    /// <exception cref="Widgets.WidgetException">The file isn't a Word document it can read.</exception>
    Task<StoryboardFile> ReadAsync(Stream content, string fileName, CancellationToken cancellationToken);
}

/// <summary>A storyboard file's text and pasted pictures.</summary>
/// <param name="Text">The text, one paragraph per line.</param>
/// <param name="Pictures">The pictures in document order.</param>
public sealed record StoryboardFile(string Text, IReadOnlyList<StoryboardPicture> Pictures);

/// <summary>A picture pasted into a storyboard.</summary>
/// <param name="Caption">Its caption or alternative text, used as its short name; empty when it has none.</param>
/// <param name="MediaType">Its media type (<c>image/png</c>, <c>image/jpeg</c>).</param>
/// <param name="Content">Its bytes.</param>
/// <param name="Line">The 1-based line of the storyboard text it sits at, so it belongs to that slide block.</param>
public sealed record StoryboardPicture(string Caption, string MediaType, ReadOnlyMemory<byte> Content, int Line);
