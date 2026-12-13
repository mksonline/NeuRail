using System.IO.Compression;
using DocumentFormat.OpenXml.Packaging;
using Flowchemy.Core.Widgets;

namespace Flowchemy.Infrastructure.Parsers;

/// <summary>
/// Reads an Office file (DOCX, PPTX, XLSX) safely: buffers it, checks the zip's entry count and unzipped size against
/// <see cref="ParserLimits"/> before the Open XML SDK sees it, and turns any format error into a
/// <see cref="WidgetException"/> that says what to do.
/// </summary>
internal static class OfficePackage
{
    /// <summary>The Open XML settings for reading: no auto-save, and every part capped in characters.</summary>
    public static OpenSettings Settings => new() { AutoSave = false, MaxCharactersInPart = ParserLimits.MaxCharactersInPart };

    /// <summary>Buffers the file and checks the zip, then opens it with <paramref name="open"/> and reads it with <paramref name="read"/>.</summary>
    public static async Task<string> ReadAsync<TPackage>(
        Stream content, string fileName, string kind, Func<Stream, TPackage> open, Func<TPackage, CancellationToken, string> read, CancellationToken cancellationToken)
        where TPackage : OpenXmlPackage
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(fileName);
        var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
        buffer.Position = 0;
        try
        {
            CheckZip(buffer, fileName);
            buffer.Position = 0;
            using var package = open(buffer);
            return read(package, cancellationToken);
        }
        // A malformed package can make the SDK throw many exception types; only cancellation and our own messages pass.
        catch (Exception exception) when (exception is not (OperationCanceledException or WidgetException or OutOfMemoryException))
        {
            throw new WidgetException(
                $"\"{fileName}\" isn't a {kind} file Flowchemy can read.",
                $"Open it in an Office program, save it again as {Path.GetExtension(fileName).ToLowerInvariant()}, and load it again.",
                exception);
        }
    }

    private static void CheckZip(Stream buffer, string fileName)
    {
        using var zip = new ZipArchive(buffer, ZipArchiveMode.Read, leaveOpen: true);
        if (zip.Entries.Count > ParserLimits.MaxPackageEntries || zip.Entries.Sum(entry => entry.Length) > ParserLimits.MaxUnzippedBytes)
        {
            throw new WidgetException(
                $"\"{fileName}\" unpacks to more than Flowchemy reads from one file.",
                "Split it into smaller files, or remove embedded media, and load it again.");
        }
    }
}
