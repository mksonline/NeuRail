using NeuRail.Core.Rendering;
using NeuRail.Core.Widgets;

namespace NeuRail.Core.Services;

/// <summary>
/// Writes a <see cref="DocumentPlan"/> as a Word document or a PDF (R3.3, DEC-094), so Document Writer makes them without
/// a file-format library or I/O of its own. Widgets reach it through <see cref="IWidgetContext.Services"/>. It writes to
/// the stream it is given and nowhere else, fetches nothing, and draws links only where <see cref="DocumentLinks"/> allows.
/// Markdown needs no service: <see cref="MarkdownWriter"/>.
/// </summary>
public interface IDocumentWriter
{
    /// <summary>Writes a Word document (.docx): Word's built-in styles, native charts with their data in an embedded workbook.</summary>
    /// <param name="plan">The document.</param>
    /// <param name="output">Where the document goes; left open.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>What the writer had to change, in plain words; empty when nothing.</returns>
    Task<IReadOnlyList<string>> WriteDocxAsync(DocumentPlan plan, Stream output, CancellationToken cancellationToken);

    /// <summary>Writes a PDF in the standard Helvetica fonts (Q12), with charts drawn as vectors.</summary>
    /// <param name="plan">The document.</param>
    /// <param name="output">Where the PDF goes; left open.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>What the writer had to change, such as characters the standard fonts can't show; empty when nothing.</returns>
    Task<IReadOnlyList<string>> WritePdfAsync(DocumentPlan plan, Stream output, CancellationToken cancellationToken);
}
