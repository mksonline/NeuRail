using NeuRail.Core.Rendering;
using NeuRail.Core.Services;

namespace NeuRail.Widgets.Tests;

/// <summary>An <see cref="IDocumentWriter"/> that records each plan and writes a few marker bytes.</summary>
internal sealed class RecordingDocumentWriter : IDocumentWriter
{
    public List<DocumentPlan> Plans { get; } = [];

    public IReadOnlyList<string> Notes { get; set; } = [];

    public async Task<IReadOnlyList<string>> WriteDocxAsync(DocumentPlan plan, Stream output, CancellationToken cancellationToken)
    {
        Plans.Add(plan);
        await output.WriteAsync("DOCX"u8.ToArray(), cancellationToken);
        return Notes;
    }

    public async Task<IReadOnlyList<string>> WritePdfAsync(DocumentPlan plan, Stream output, CancellationToken cancellationToken)
    {
        Plans.Add(plan);
        await output.WriteAsync("PDF"u8.ToArray(), cancellationToken);
        return Notes;
    }
}
