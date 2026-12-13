namespace Flowchemy.Infrastructure.Parsers;

/// <summary>
/// The limits every document parser applies on top of the file size limit (R1.56): the most text one document yields,
/// and for Office files, which are zip packages, the most entries and unzipped bytes, so a zip bomb fails fast.
/// </summary>
public static class ParserLimits
{
    /// <summary>The most characters one parsed document holds; the rest is dropped with a note.</summary>
    public const int MaxCharacters = 2_000_000;

    /// <summary>The most entries an Office package may hold.</summary>
    public const int MaxPackageEntries = 10_000;

    /// <summary>The most bytes an Office package may unzip to.</summary>
    public const long MaxUnzippedBytes = 256L * 1024 * 1024;

    /// <summary>The most characters one XML part of an Office package may hold, enforced by the Open XML SDK.</summary>
    public const long MaxCharactersInPart = 64L * 1024 * 1024;
}
