using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using NeuRail.Core.Artifacts;
using NeuRail.Core.Widgets;

namespace NeuRail.Core.Data;

/// <summary>
/// A deck package (DEC-086), the value of the <c>deck</c> data type: the deck's file, the package's artifact subject and
/// the manifest. The .pptx is a Files artifact linked by <see cref="File"/> (DEC-099); the package lives in the artifact area
/// (DEC-088) as Packages artifacts of the producing step: the manifest (kind <c>manifest</c>, subject
/// <see cref="Subject"/>), the rows behind each chart and table (kind <c>data</c>, subject <c>&lt;subject&gt;.s03-chart1</c>,
/// the name in <see cref="DeckElement.Data"/>) and each picture (kind <c>asset</c>, subject <c>&lt;subject&gt;.warehouse</c>,
/// the name in <see cref="DeckElement.File"/>).
/// </summary>
/// <param name="Store">The store the deck's inputs were read from, without <c>$store:</c>; media widgets read from it by default.</param>
/// <param name="DeckPath">The .pptx's path inside a store, from decks saved before DEC-099; empty now (see <see cref="File"/>).</param>
/// <param name="Subject">The package's artifact subject, such as <c>steering-q3</c>.</param>
/// <param name="Manifest">The manifest.</param>
public sealed record DeckPackage(string Store, string DeckPath, string Subject, DeckManifest Manifest)
{
    /// <summary>
    /// The package's pieces as Presentation kept them (the manifest, rows and pictures), so a widget downstream in the same
    /// project can open them through its own artifact store (DEC-097); empty when the store kept nothing.
    /// </summary>
    public IReadOnlyList<ArtifactRef> Pieces { get; init; } = [];

    /// <summary>
    /// The deck's .pptx, kept in the workspace (DEC-099); <see langword="null"/> after a plan preview, which keeps no file.
    /// Save to Store delivers it; <see cref="DeckPath"/> stays empty since Presentation no longer saves to a store.
    /// </summary>
    public FileLink? File { get; init; }

    /// <summary>
    /// The deck's label (DEC-099): the highest of the stores and data it was made from and Presentation's floor;
    /// <see langword="null"/> when unknown (a deck from an older run), which media widgets treat as Confidential when
    /// nothing else is known.
    /// </summary>
    public Sensitivity? Sensitivity { get; init; }

    /// <summary>The artifact subject of one piece of a package: <c>steering-q3</c> and <c>s03-chart1</c> → <c>steering-q3.s03-chart1</c>.</summary>
    /// <param name="subject">The package's subject.</param>
    /// <param name="name">The piece's name, from <see cref="DeckElement.Data"/> or <see cref="DeckElement.File"/>.</param>
    /// <returns>The piece's subject.</returns>
    public static string PieceSubject(string subject, string name)
    {
        ArgumentNullException.ThrowIfNull(subject);
        ArgumentNullException.ThrowIfNull(name);
        return subject + "." + name;
    }
}

/// <summary>Reads and writes <c>manifest.json</c> with source-generated metadata (WASM-safe, no reflection).</summary>
public static class DeckManifestSerializer
{
    /// <summary>The largest manifest read, in bytes.</summary>
    public const int MaxBytes = 4 * 1024 * 1024;

    /// <summary>Writes a manifest as indented UTF-8 JSON in camel case, nulls left out.</summary>
    /// <param name="manifest">The manifest.</param>
    /// <returns>The JSON's bytes.</returns>
    public static byte[] Write(DeckManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        return JsonSerializer.SerializeToUtf8Bytes(manifest, DeckJsonContext.Default.DeckManifest);
    }

    /// <summary>Reads a manifest.</summary>
    /// <param name="json">The JSON's bytes.</param>
    /// <returns>The manifest.</returns>
    /// <exception cref="WidgetException">It is too large, isn't a manifest, or has a version this NeuRail doesn't read.</exception>
    public static DeckManifest Read(ReadOnlySpan<byte> json)
    {
        if (json.Length > MaxBytes)
        {
            throw new WidgetException($"The deck manifest is larger than {MaxBytes / (1024 * 1024)} MB.", "Build the deck again with Presentation.");
        }

        DeckManifest? manifest;
        try
        {
            manifest = JsonSerializer.Deserialize(json, DeckJsonContext.Default.DeckManifest);
        }
        catch (JsonException exception)
        {
            throw new WidgetException($"The deck manifest can't be read: {exception.Message}", "Build the deck again with Presentation.");
        }

        if (manifest is null || manifest.Deck is null || manifest.Slides is null || manifest.Warnings is null)
        {
            throw new WidgetException("The deck manifest is empty or incomplete.", "Build the deck again with Presentation.");
        }

        if (!manifest.Version.StartsWith("1.", StringComparison.Ordinal))
        {
            throw new WidgetException($"The deck manifest is version {manifest.Version}; this NeuRail reads version 1.", "Build the deck again with this NeuRail.");
        }

        if (manifest.Slides.Count > DeckManifest.MaxSlides)
        {
            throw new WidgetException($"The deck manifest has more than {DeckManifest.MaxSlides} slides.", "Split the deck.");
        }

        return manifest;
    }

    /// <summary>Reads a manifest from text.</summary>
    /// <param name="json">The JSON.</param>
    /// <returns>The manifest.</returns>
    public static DeckManifest Read(string json) => Read(Encoding.UTF8.GetBytes(json ?? string.Empty));
}

/// <summary>Source-generated JSON metadata for the deck manifest.</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = true,
    MaxDepth = 32)]
[JsonSerializable(typeof(DeckManifest))]
[JsonSerializable(typeof(DeckPackage))]
internal sealed partial class DeckJsonContext : JsonSerializerContext;
