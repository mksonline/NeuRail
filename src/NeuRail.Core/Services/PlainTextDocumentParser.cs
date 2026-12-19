using System.Text;
using NeuRail.Core.Data;

namespace NeuRail.Core.Services;

/// <summary>
/// Reads plain text and Markdown files (<c>.md</c>, <c>.txt</c>) as UTF-8, honouring a byte order mark, with every line
/// ending normalized to <c>\n</c>. It is built in, like <see cref="EchoChatClient"/>, so every installation and the
/// TestKit can read text documents without extra packages.
/// </summary>
public sealed class PlainTextDocumentParser : IDocumentParser
{
    /// <inheritdoc />
    public IReadOnlyList<string> Extensions { get; } = [".md", ".txt"];

    /// <inheritdoc />
    public async Task<Document> ParseAsync(Stream content, string fileName, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(fileName);
        using var reader = new StreamReader(content, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        var text = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        return new Document(fileName, text.ReplaceLineEndings("\n"));
    }
}
