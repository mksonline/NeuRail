using NeuRail.Core.Rendering;
using NeuRail.Core.Services;

namespace NeuRail.Infrastructure.Documents;

/// <summary>
/// The built-in <see cref="IDocumentWriter"/> (R3.3, DEC-094): Word documents with the Open XML SDK and native charts,
/// PDFs with PdfPig's builder in the standard fonts. Both are already used by NeuRail (spreadsheets, PDF reading), so no
/// package was added. It holds no state, so one instance serves every run.
/// </summary>
public sealed class DocumentWriter : IDocumentWriter
{
    /// <inheritdoc />
    public Task<IReadOnlyList<string>> WriteDocxAsync(DocumentPlan plan, Stream output, CancellationToken cancellationToken) =>
        OpenXmlDocumentWriter.WriteAsync(plan, output, cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<string>> WritePdfAsync(DocumentPlan plan, Stream output, CancellationToken cancellationToken) =>
        PdfDocumentWriter.WriteAsync(plan, output, cancellationToken);
}
