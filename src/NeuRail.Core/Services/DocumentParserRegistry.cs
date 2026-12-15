namespace NeuRail.Core.Services;

/// <summary>
/// The document parsers an installation has, by file extension. The Document Loader finds its parser here, and uploads
/// accept the same extensions. Register it once per host, after the parsers:
/// <c>services.AddSingleton&lt;DocumentParserRegistry&gt;()</c>.
/// </summary>
public sealed class DocumentParserRegistry
{
    private readonly Dictionary<string, IDocumentParser> _parsers = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Creates a registry.</summary>
    /// <param name="parsers">The parsers. Each extension can belong to one parser only.</param>
    /// <exception cref="ArgumentException">An extension isn't lowercase letters and digits after a dot, or two parsers claim it.</exception>
    public DocumentParserRegistry(IEnumerable<IDocumentParser> parsers)
    {
        ArgumentNullException.ThrowIfNull(parsers);
        foreach (var parser in parsers)
        {
            foreach (var extension in parser.Extensions)
            {
                if (!IsExtension(extension))
                {
                    throw new ArgumentException($"\"{extension}\" isn't a file extension such as \".md\".", nameof(parsers));
                }

                if (!_parsers.TryAdd(extension, parser))
                {
                    throw new ArgumentException($"Two document parsers read \"{extension}\" files.", nameof(parsers));
                }
            }
        }

        Extensions = [.. _parsers.Keys.Order(StringComparer.Ordinal)];
    }

    /// <summary>The file extensions the registered parsers read, in alphabetical order, for example <c>.md</c>, <c>.txt</c>.</summary>
    public IReadOnlyList<string> Extensions { get; }

    /// <summary>Finds the parser for a file by its extension, ignoring case.</summary>
    /// <param name="fileName">The file name, for example <c>notes.MD</c>.</param>
    /// <returns>The parser, or <see langword="null"/> when no parser reads that extension.</returns>
    public IDocumentParser? Find(string fileName)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        return _parsers.GetValueOrDefault(Path.GetExtension(fileName));
    }

    private static bool IsExtension(string extension) =>
        extension is ['.', _, ..] && extension[1..].All(character => char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character));
}
