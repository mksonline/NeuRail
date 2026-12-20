using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Artifacts;
using NeuRail.Core.Data;

namespace NeuRail.Widgets.Media.Shared;

/// <summary>A table piece of a deck package: its header and rows as text.</summary>
/// <param name="Header">The column names.</param>
/// <param name="Rows">The rows.</param>
internal sealed record DeckTable(IReadOnlyList<string> Header, IReadOnlyList<IReadOnlyList<string>> Rows);

/// <summary>
/// Reads the pieces of a deck package (DEC-096, DEC-097) for the widgets downstream of Presentation: the rows behind a
/// chart or table and the pictures, through the reading widget's own artifact store, with size limits. A piece that
/// isn't kept (the store keeps nothing, or it was swept) reads as null, and the caller falls back.
/// </summary>
/// <param name="package">The deck package.</param>
/// <param name="artifacts">The reading widget's artifact store.</param>
internal sealed class DeckReader(DeckPackage package, IArtifactStore artifacts)
{
    /// <summary>The largest data piece read, in bytes.</summary>
    public const int MaxDataBytes = 8 * 1024 * 1024;

    /// <summary>The largest picture read, in bytes.</summary>
    public const int MaxPictureBytes = 20 * 1024 * 1024;

    /// <summary>The deck package.</summary>
    public DeckPackage Package { get; } = package;

    /// <summary>The chart behind an element, from its data piece.</summary>
    /// <param name="element">The element, with <see cref="DeckElement.Data"/>.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The chart, or null when the piece isn't kept or isn't a chart.</returns>
    public async Task<ChartSpec?> ChartAsync(DeckElement element, CancellationToken cancellationToken) =>
        element.Data is { } name && await JsonAsync(name, cancellationToken) is JsonObject json && json["series"] is JsonArray ? ReadChart(json) : null;

    /// <summary>The table behind an element, from its data piece.</summary>
    /// <param name="element">The element, with <see cref="DeckElement.Data"/>.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The table, or null when the piece isn't kept or isn't a table.</returns>
    public async Task<DeckTable?> TableAsync(DeckElement element, CancellationToken cancellationToken) =>
        element.Data is { } name && await JsonAsync(name, cancellationToken) is JsonObject json && json["header"] is JsonArray header && json["rows"] is JsonArray rows
            ? new DeckTable([.. header.Select(Text)], [.. rows.OfType<JsonArray>().Take(500).Select(row => (IReadOnlyList<string>)[.. row.Select(Text)])])
            : null;

    /// <summary>The picture of an element, from its asset piece.</summary>
    /// <param name="element">The element, with <see cref="DeckElement.File"/>.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The picture's media type and bytes, or null when it isn't kept.</returns>
    public async Task<(string MediaType, byte[] Content)?> PictureAsync(DeckElement element, CancellationToken cancellationToken)
    {
        if (element.File is not { } name || Find(name, "asset") is not { } piece || piece.Size > MaxPictureBytes)
        {
            return null;
        }

        var content = await ReadAsync(piece, MaxPictureBytes, cancellationToken);
        return content is null ? null : (piece.MediaType, content);
    }

    /// <summary>Reads a chart piece's JSON (<c>ArtifactJson.Chart</c>).</summary>
    /// <param name="json">The JSON.</param>
    /// <returns>The chart.</returns>
    internal static ChartSpec ReadChart(JsonObject json)
    {
        var kind = Enum.TryParse<ChartKind>((string?)json["kind"], ignoreCase: true, out var parsed) ? parsed : ChartKind.Bar;
        var labels = (json["labels"] as JsonArray ?? []).Take(ChartSpec.MaxLabels).Select(Text).ToList();
        var series = (json["series"] as JsonArray ?? []).OfType<JsonObject>().Take(ChartSpec.MaxSeries)
            .Select(item => new ChartSeries(Text(item["name"]), [.. (item["values"] as JsonArray ?? []).Take(ChartSpec.MaxLabels).Select(Number)]))
            .ToList();
        return new ChartSpec(kind, Text(json["title"]), Text(json["xLabel"]), Text(json["yLabel"]), labels, series);
    }

    private ArtifactRef? Find(string name, string kind)
    {
        var subject = DeckPackage.PieceSubject(Package.Subject, name);
        return Package.Pieces.FirstOrDefault(piece => piece.Kind == kind && string.Equals(piece.Subject, subject, StringComparison.Ordinal));
    }

    private async Task<JsonNode?> JsonAsync(string name, CancellationToken cancellationToken)
    {
        if (Find(name, "data") is not { } piece || piece.Size > MaxDataBytes || await ReadAsync(piece, MaxDataBytes, cancellationToken) is not { } content)
        {
            return null;
        }

        try
        {
            return JsonNode.Parse(content, documentOptions: new JsonDocumentOptions { MaxDepth = 16 });
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task<byte[]?> ReadAsync(ArtifactRef piece, int limit, CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = await artifacts.OpenReadAsync(piece, cancellationToken);
            using var copy = new MemoryStream();
            var buffer = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(buffer, cancellationToken)) > 0)
            {
                if (copy.Length + read > limit)
                {
                    return null;
                }

                copy.Write(buffer, 0, read);
            }

            return copy.ToArray();
        }
        catch (FileNotFoundException)
        {
            return null;
        }
    }

    private static string Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : node?.ToJsonString() ?? string.Empty;

    private static decimal? Number(JsonNode? node) => node is JsonValue value && value.TryGetValue<decimal>(out var number) ? number : null;
}

