using NeuRail.Core.Data;
using NeuRail.Core.Widgets;

namespace NeuRail.Core.Services;

/// <summary>
/// Reads one or more file formats into a <see cref="Document"/>. The Document Loader picks the parser by file extension
/// through <see cref="DocumentParserRegistry"/>, so a new format is a new parser and one registration, with no widget
/// changes: <c>services.AddSingleton&lt;IDocumentParser, MyParser&gt;()</c>.
/// </summary>
public interface IDocumentParser
{
    /// <summary>The file extensions this parser reads: lowercase, with the dot, for example <c>.md</c>.</summary>
    IReadOnlyList<string> Extensions { get; }

    /// <summary>Reads a document.</summary>
    /// <param name="content">The file's content. The caller disposes it.</param>
    /// <param name="fileName">The file name, which becomes the document's name.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The document.</returns>
    /// <exception cref="WidgetException">The file can't be read; the message says why.</exception>
    Task<Document> ParseAsync(Stream content, string fileName, CancellationToken cancellationToken);
}
