using System.Text;
using NeuRail.Core.Artifacts;
using NeuRail.Core.Data;
using NeuRail.Core.Widgets;

namespace NeuRail.Core.Tests.Data;

/// <summary>The deck manifest (DEC-086, DEC-095): it round-trips, refuses what it can't read, and reads as text.</summary>
public sealed class DeckManifestTests
{
    private static DeckManifest Sample() => new(
        DeckManifest.CurrentVersion,
        new DeckInfo("Q3 steering", "en-CA", "confident", new DeckTheme("#1F6FEB", "Segoe UI")) { Audience = "Steering committee", KeyMessage = "Approve phase 2" },
        [
            new DeckSlide(3, "Q3 beat target by 12%", "Chart + points",
                [
                    new DeckElement("title", "text") { Text = "Q3 beat target by 12%", Bounds = new DeckBounds(0.045, 0.0467, 0.91, 0.1267) },
                    new DeckElement("chart1", "chart") { ChartType = "clusteredBar", Data = "data/s03-chart1.json", Categories = ["Q1", "Q2", "Q3", "Q4"], Highlight = ["Q3"] },
                    new DeckElement("point1", "bullet") { Text = "Q3 is the standout" },
                ],
                new DeckNotes([new DeckBeat("chart1", "Revenue by quarter.", "Revenue by quarter."), new DeckBeat("chart1>Q3", "Q3 is 12% above.", "Q three is twelve percent above.") { Highlight = ["Q3"] }], Authored: true))
            {
                KeyMessage = "Q3 beat target by 12%",
                Video = new DeckVideo { Show = "the Q3 bar", Special = ["zoom"] },
                Sources = ["Sales › Orders: Quarter, Revenue › Actual"],
                Shortened = ["A much longer headline"],
            },
        ],
        [new DeckWarning(3, "FCH8105", "used \"Region Name\" for \"Region\"")]);

    [Fact]
    public void Write_ThenRead_GivesTheSameManifest()
    {
        var manifest = Sample();

        var read = DeckManifestSerializer.Read(DeckManifestSerializer.Write(manifest));

        Assert.Equal(Encoding.UTF8.GetString(DeckManifestSerializer.Write(manifest)), Encoding.UTF8.GetString(DeckManifestSerializer.Write(read)));
        Assert.Equal("Q3 steering", read.Deck.Title);
        Assert.Equal("Revenue by quarter. Q3 is 12% above.", read.Slides[0].Notes.Display);
        Assert.Equal("Revenue by quarter. Q three is twelve percent above.", read.Slides[0].Notes.Spoken);
    }

    [Fact]
    public void Write_UsesCamelCaseAndLeavesNullsOut()
    {
        var json = Encoding.UTF8.GetString(DeckManifestSerializer.Write(Sample()));

        Assert.Contains("\"keyMessage\"", json, StringComparison.Ordinal);
        Assert.Contains("\"chartType\": \"clusteredBar\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"storyboardSlide\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"display\": \"Revenue by quarter. Q3", json, StringComparison.Ordinal); // the joined notes aren't stored twice
    }

    [Theory]
    [InlineData("""{"version":"2.0","deck":{"title":"t","language":"en","theme":{"accent":"#000000","font":"f"}},"slides":[],"warnings":[]}""", "version 2.0")]
    [InlineData("""{"version":"1.0"}""", "incomplete")]
    [InlineData("""not json""", "can't be read")]
    [InlineData("""null""", "incomplete")]
    public void Read_NotAManifestItReads_SaysWhy(string json, string reason)
    {
        var error = Assert.Throws<WidgetException>(() => DeckManifestSerializer.Read(json));

        Assert.Contains(reason, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Read_TooLarge_IsRefused()
    {
        var error = Assert.Throws<WidgetException>(() => DeckManifestSerializer.Read(new byte[DeckManifestSerializer.MaxBytes + 1]));

        Assert.Contains("larger than", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Read_TooManySlides_IsRefused()
    {
        var slides = Enumerable.Range(1, DeckManifest.MaxSlides + 1).Select(number => new DeckSlide(number, "s", "Bullets", [], new DeckNotes([], false))).ToList();
        var json = DeckManifestSerializer.Write(Sample() with { Slides = slides });

        Assert.Throws<WidgetException>(() => DeckManifestSerializer.Read(json));
    }

    [Fact]
    public void PieceSubject_JoinsThePackageAndThePieceWithADot() => Assert.Equal("steering-q3.s03-chart1", DeckPackage.PieceSubject("steering-q3", "s03-chart1"));

    [Fact]
    public void DeckToText_ListsEachSlideWithItsSpokenNotes()
    {
        var registry = DataTypeRegistry.Default;

        var text = (string)registry.FindConverter("deck", "text")!.Convert(new DeckPackage("Steering", "Decks/q3.pptx", "q3", Sample()));

        Assert.Equal("# Q3 steering\n\nDecks/q3.pptx\n\n## 3. Q3 beat target by 12%\n\nRevenue by quarter. Q three is twelve percent above.\n", text);
        Assert.True(registry.CanLink("deck", "text"));
        Assert.StartsWith("# Q3 steering\n\nNo file (plan preview)\n", (string)registry.FindConverter("deck", "text")!.Convert(new DeckPackage("Steering", string.Empty, "q3", Sample())), StringComparison.Ordinal);
        var file = new FileLink("q3.pptx", new ArtifactRef("1", "q3--deck--00000000.pptx", "h", ArtifactFolder.Files, "q3", "deck", MediaTypes.Pptx, 10));
        Assert.StartsWith("# Q3 steering\n\nq3.pptx\n", (string)registry.FindConverter("deck", "text")!.Convert(new DeckPackage("Steering", string.Empty, "q3", Sample()) { File = file }), StringComparison.Ordinal);
    }
}
