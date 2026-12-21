using System.Buffers.Binary;
using System.Text.Json.Nodes;
using NeuRail.Core.Artifacts;
using NeuRail.Core.Data;
using NeuRail.TestKit;
using NeuRail.Widgets.Shared;

namespace NeuRail.Widgets.Tests.Media;

/// <summary>A small deck package for Doodle Video tests: a manifest and its pieces kept in a memory artifact store.</summary>
internal static class DoodleDeck
{
    public const string Subject = "steering";

    public static readonly ChartSpec Revenue = new(ChartKind.Bar, "Revenue", "Quarter", "Revenue", ["Q1", "Q2", "Q3", "Q4"], [new ChartSeries("Actual", [10m, 12m, 15m, 14m]), new ChartSeries("Target", [9m, 12m, 13m, 15m])]);

    /// <summary>Five slides: title only; points; chart with beats; pivot; picture.</summary>
    public static DeckManifest Manifest(string accent = "#1F6FEB") => new(
        "1.0",
        new DeckInfo("Q3 update", "en-CA", "Formal", new DeckTheme(accent, "Calibri")),
        [
            Slide(1, "Order Platform Modernization", [], Say("Welcome to the Q3 update.")),
            Slide(2, "Where we are", [Point(1, "Integration with the ERP is live"), Point(2, "Customer portal launched in Ontario")],
                Say("Integration with the ERP is now live. The customer portal launched in Ontario. That covers our progress.")),
            Slide(3, "Revenue vs target", [new DeckElement("chart1", "chart") { ChartType = "clusteredBar", Data = "s03-chart1", Categories = ["Q1", "Q2", "Q3", "Q4"], Highlight = ["Q3"] }],
                new DeckNotes([new DeckBeat("chart1", "Revenue grew every quarter.", "Revenue grew every quarter."), new DeckBeat("chart1>Q3", "Q3 is 12% above target.", "Q3 is twelve percent above target.") { Highlight = ["twelve percent"] }], true)) with
            {
                Video = new DeckVideo { Show = "A rising arrow over Q3" },
            },
            Slide(4, "Orders by channel", [new DeckElement("table1", "table") { ChartType = "pivotTable", Data = "s04-table1", Categories = ["Ontario", "Quebec"] }], Say("Online leads in every region.")) with
            {
                KeyMessage = "Online orders now lead in Ontario.",
            },
            Slide(5, "Fulfilment centre", [new DeckElement("warehouse", "image") { File = "warehouse" }], Say("This is the new warehouse.")),
        ],
        []);

    public static DeckSlide Slide(int number, string title, IReadOnlyList<DeckElement> elements, DeckNotes notes) =>
        new(number, title, "Title and Content", [new DeckElement("title", "text") { Text = title }, .. elements], notes);

    public static DeckElement Point(int number, string text) => new($"point{number}", "bullet") { Text = text };

    public static DeckNotes Say(string text) => new([new DeckBeat(null, text, text)], true);

    /// <summary>Keeps the manifest's pieces and returns the package.</summary>
    public static async Task<DeckPackage> KeepAsync(MemoryArtifactStore store, DeckManifest? manifest = null, Sensitivity? sensitivity = null, bool pieces = true)
    {
        manifest ??= Manifest();
        var kept = new List<ArtifactRef>();
        if (pieces)
        {
            kept.Add((await store.PutAsync(ArtifactDraft.Json(ArtifactFolder.Packages, Subject, "manifest", JsonNode.Parse(DeckManifestSerializer.Write(manifest))) with { Sensitivity = sensitivity }, CancellationToken.None))!);
            kept.Add((await store.PutAsync(Piece("s03-chart1", "data", ArtifactJson.Chart(Revenue), sensitivity), CancellationToken.None))!);
            var table = new JsonObject
            {
                ["header"] = new JsonArray("Region", "Online", "Store"),
                ["rows"] = new JsonArray(new JsonArray("Ontario", "120", "80"), new JsonArray("Quebec", "90", "95"), new JsonArray("Total", "210", "175")),
            };
            kept.Add((await store.PutAsync(Piece("s04-table1", "data", table, sensitivity), CancellationToken.None))!);
            kept.Add((await store.PutAsync(new ArtifactDraft(ArtifactFolder.Packages, DeckPackage.PieceSubject(Subject, "warehouse"), "asset", "image/png", Png(400, 200)) { Sensitivity = sensitivity }, CancellationToken.None))!);
            kept = [.. kept.Select(piece => piece with { Sensitivity = sensitivity })];
        }

        return new DeckPackage("Steering", "Decks/steering-q3.pptx", Subject, manifest) { Pieces = kept };
    }

    /// <summary>The header of a PNG of a size (enough for its size to be read).</summary>
    public static byte[] Png(int width, int height)
    {
        var bytes = new byte[32];
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R' }.CopyTo(bytes, 0);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(16), (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(20), (uint)height);
        return bytes;
    }

    /// <summary>The start of a JPEG of a size: SOI, an APP0 segment, then SOF0.</summary>
    public static byte[] Jpeg(int width, int height)
    {
        var bytes = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0, 4, 0, 0, 0xFF, 0xC0, 0, 11, 8, 0, 0, 0, 0, 3, 0, 0, 0 };
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(13), (ushort)height);
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(15), (ushort)width);
        return bytes;
    }

    private static ArtifactDraft Piece(string name, string kind, JsonNode json, Sensitivity? sensitivity) =>
        ArtifactDraft.Json(ArtifactFolder.Packages, DeckPackage.PieceSubject(Subject, name), kind, json) with { Sensitivity = sensitivity };
}
