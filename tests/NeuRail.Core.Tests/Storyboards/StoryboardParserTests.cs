using NeuRail.Core.Storyboards;
using NeuRail.Core.Validation;
using NeuRail.TestKit.Media;

namespace NeuRail.Core.Tests.Storyboards;

/// <summary>The storyboard grammar (R3.4, DEC-085, plan §5): one parser for presentation, video and narration storyboards.</summary>
public sealed class StoryboardParserTests
{
    [Fact]
    public void Parse_SteeringStoryboard_ReadsHeaderSourcesImagesAndTenSlides()
    {
        var result = StoryboardParser.Parse(SteeringFixture.Storyboard);

        Assert.Empty(result.Issues);
        var document = result.Document;
        Assert.Equal(StoryboardKind.Presentation, document.Kind);
        Assert.Equal("Order Platform Modernization – Q3 Update", document.Title);
        Assert.Equal(("Steering committee, non-technical", "Formal", 10, "en-CA"), (document.Audience, document.Tone, document.SlideCount, document.Language));
        Assert.Equal("The program is on track and needs one funding decision.", document.KeyMessage);
        Assert.Equal("Sales_Ops_2026.xlsx", document.SourceFile("sales"));
        Assert.Equal("fulfilment_centre.png", document.ImageFile("Warehouse"));
        Assert.Null(document.SourceFile("Nope"));
        Assert.Null(document.ImageFile("Nope"));
        Assert.Equal(Enumerable.Range(1, 10), document.Slides.Select(slide => slide.Number));

        var revenue = document.Slides[2];
        Assert.Equal(("Revenue vs target", "revenue", "Chart + points", "Q3 beat target by 12%."), (revenue.Title, revenue.Anchor, revenue.Layout, revenue.KeyMessage));
        Assert.StartsWith("Bar chart comparing", revenue.Chart, StringComparison.Ordinal);
        var data = Assert.Single(revenue.Data);
        Assert.Equal(("Sales", "Orders"), (data.Alias, data.Sheet));
        Assert.Equal(["Quarter", "Revenue › Actual", "Revenue › Target"], data.Columns);
        Assert.Equal(["Every quarter grew on the last", "Q3 is the best quarter so far"], revenue.Content.Select(line => line.Text));
        Assert.All(revenue.Content, line => Assert.Equal(1, line.Level));
        Assert.Equal(2, revenue.Notes!.Beats.Count);
        Assert.Equal(new ElementRef(ElementKind.Chart, 1, "Q3"), revenue.Notes.Beats[1].On);
        Assert.Equal("twelve percent", revenue.Notes.Beats[1].Highlight);
        Assert.Equal("Q3 is the standout – twelve percent above target.", revenue.Notes.Beats[1].Say);
        Assert.Equal("A rising arrow over Q3", revenue.Video!.Show);

        var spend = document.Slides[5];
        Assert.Equal(2, spend.Data.Count);
        Assert.Equal("Quarter", spend.MatchOn);
        Assert.Equal("Overall we have spent four percent less than planned, while revenue kept growing.", spend.Notes!.Say);

        var integration = document.Slides[7];
        var image = Assert.Single(integration.Images);
        Assert.Equal(("integration", ImageTreatment.Redraw, ImagePosition.Auto), (image.Alias, image.Treatment, image.Position));
        Assert.Equal("Up to 5 boxes along the order flow only.", integration.Simplify);
        Assert.Equal(["box>Portal", "box>API Gateway", "box>Order Service", "box>ERP"], integration.Notes!.Beats.Select(beat => beat.On!.Id));
        Assert.Null(document.Slides[4].Notes);
        Assert.Equal((ImagePosition.Left, ImageTreatment.Keep), (document.Slides[8].Images[0].Position, document.Slides[8].Images[0].Treatment));
    }

    [Fact]
    public void Parse_LabelsInAnyCaseWithArrowsAndContinuation_ReadLikeTheCanonicalForm()
    {
        var result = StoryboardParser.Parse("""
            presentation
            title: Deck
            slide 1 - First
            layout: Chart
            data: Sales > Orders: Region > Name, "Revenue, net", "A › B"
            Key message: The first line
            runs on here.
            NOTES:
            SAY: Here's the thing: revenue grew.
            Note: this stays text.
            """);

        Assert.Empty(result.Issues);
        var slide = Assert.Single(result.Document.Slides);
        Assert.Equal("First", slide.Title);
        Assert.Equal("Chart", slide.Layout);
        Assert.Equal(["Region › Name", "Revenue, net", "A › B"], slide.Data[0].Columns);
        Assert.Equal("The first line runs on here.", slide.KeyMessage);
        Assert.Equal("Here's the thing: revenue grew. Note: this stays text.", slide.Notes!.Say);
        Assert.Equal("Deck", result.Document.Title);
    }

    [Fact]
    public void Parse_ContentBulletsSubBulletsAndWrappedLines_KeepLevels()
    {
        var slide = Single("""
            SLIDE 1 – A
            CONTENT: An intro line
            - First point
              that wraps
              - A sub-point
            • Second point
            """);

        Assert.Equal([("An intro line", 0), ("First point that wraps", 1), ("A sub-point", 2), ("Second point", 1)], slide.Content.Select(line => (line.Text, line.Level)));
    }

    [Fact]
    public void Parse_UnknownAllCapsLabelAndLooseText_AreKeptWithWarnings()
    {
        var result = StoryboardParser.Parse("""
            PRESENTATION
            Title: A
            Colour: blue
            SLIDE 1 – A
            stray text
            FOOTNOTE: see appendix
            """);

        Assert.Equal([IssueCodes.StoryboardUnknownLabel, IssueCodes.StoryboardUnknownLabel, IssueCodes.StoryboardUnknownLabel], result.Issues.Select(issue => issue.Code));
        Assert.Equal([3, 5, 6], result.Issues.Select(issue => issue.Line));
        Assert.Equal("blue", result.Document.Field("colour"));
        Assert.Equal("see appendix", result.Document.Slides[0].Field("FOOTNOTE"));
        Assert.Equal("stray text", result.Document.Slides[0].Field(string.Empty));
    }

    [Fact]
    public void Parse_GapsDuplicatesAndAWrongSlideCount_AreWarningsInDocumentOrder()
    {
        var result = StoryboardParser.Parse("PRESENTATION\nSlides: 5\nSLIDE 1 – A\nSLIDE 3 – B\nSLIDE 3 – C\n");

        Assert.False(result.HasErrors);
        Assert.Equal([IssueCodes.StoryboardNumbering, IssueCodes.StoryboardSlideCount], result.Issues.Select(issue => issue.Code));
        Assert.Contains("used twice: 3; missing: 2", result.Issues[0].Message, StringComparison.Ordinal);
        Assert.Equal(["A", "B", "C"], result.Document.Slides.Select(slide => slide.Title));
    }

    [Fact]
    public void Parse_OpenItems_IsAnErrorAndKeepsTheItems()
    {
        var result = StoryboardParser.Parse("SLIDE 1 – A\nSAY: Hi.\nOpen items: confirm the date\n- ask finance\n");

        Assert.True(result.HasErrors);
        var issue = Assert.Single(result.Issues);
        Assert.Equal((IssueCodes.StoryboardOpenItems, 3), (issue.Code, issue.Line));
        Assert.Equal(["confirm the date", "- ask finance"], result.Document.OpenItems);
        Assert.Equal("Hi.", result.Document.Slides[0].Notes!.Say);
    }

    [Theory]
    [InlineData("SLIDE 2 shows revenue", "isn't a slide line")]
    [InlineData("SCENE somewhere", "isn't a scene line")]
    [InlineData("DATA: Sales Orders Quarter", "needs a colon")]
    [InlineData("DATA: Sales: Quarter", "starts with the source and the sheet")]
    [InlineData("DATA: Sales › Orders: Quarter, ", "is empty")]
    [InlineData("DATA: Sales › Orders: Revenue ›", "is empty or has an empty part")]
    [InlineData("IMAGE: warehouse, upside-down", "isn't a position")]
    [InlineData("IMAGE: a, b, c, d", "isn't an IMAGE line")]
    [InlineData("NOTES:\nBEAT 1\nON: point", "needs its number")]
    [InlineData("NOTES:\nBEAT 1\nON: box ›", "slide part")]
    [InlineData("NOTES:\nBEAT 1\nON: arrow › A", "two ends")]
    [InlineData("NOTES:\nBEAT 1\nON: title › x", "isn't a slide part NeuRail knows")]
    [InlineData("NOTES:\nBEAT one", "isn't a beat line")]
    public void Parse_BadLines_AreGrammarErrorsWithTheirLine(string block, string message)
    {
        var result = StoryboardParser.Parse("SLIDE 1 – A\n" + block);

        var issue = Assert.Single(result.Issues, issue => issue.Severity == IssueSeverity.Error);
        Assert.Equal(IssueCodes.StoryboardSyntax, issue.Code);
        Assert.Contains(message, issue.Message, StringComparison.Ordinal);
        Assert.NotNull(issue.Line);
        Assert.StartsWith($"Line {issue.Line}:", issue.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_AliasWithAnEqualsSignInTheFile_SplitsAtTheFirst()
    {
        var result = StoryboardParser.Parse("SOURCES\nSales = a=b.xlsx\nSLIDE 1 – A\n");

        Assert.Empty(result.Issues);
        Assert.Equal("a=b.xlsx", result.Document.SourceFile("Sales"));
    }

    [Fact]
    public void Parse_VeryLongLine_IsAnErrorQuotedShort()
    {
        var result = StoryboardParser.Parse("SOURCES\n" + new string(' ', 5) + "x" + new string(' ', 20_000) + "y\nIMAGES\n" + new string('z', 500) + "\nSLIDE 1 – A\n");

        Assert.Equal(2, result.Issues.Count);
        Assert.Contains("has 20,002 characters", result.Issues[0].Message, StringComparison.Ordinal);
        Assert.Contains("\"" + new string('z', 80) + "…\" isn't a IMAGES line", result.Issues[1].Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("SOURCES\nSales Orders.xlsx", "isn't a SOURCES line")]
    [InlineData("SOURCES\n[short name] = [file name]", "replace any [placeholder]")]
    [InlineData("SOURCES\nSales = a.xlsx\nIMAGES\nsales = b.png", "used twice")]
    [InlineData("SOURCES\n= a.xlsx", "isn't a SOURCES line")]
    [InlineData("IMAGES\nlogo =   ", "isn't a IMAGES line")]
    public void Parse_BadAliasLines_AreErrors(string block, string text)
    {
        var result = StoryboardParser.Parse(block + "\nSLIDE 1 – A\n");

        var issue = Assert.Single(result.Issues);
        Assert.Equal(IssueCodes.StoryboardSyntax, issue.Code);
        Assert.Contains(text, issue.Message + issue.Recommendation, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_NoSlides_IsAnErrorForAPresentation() =>
        Assert.Equal(IssueCodes.StoryboardSyntax, Assert.Single(StoryboardParser.Parse("PRESENTATION\nTitle: A\n").Issues).Code);

    [Fact]
    public void Parse_TooLong_IsAnError()
    {
        var result = StoryboardParser.Parse(new string('x', StoryboardLimits.MaxCharacters + 1));

        Assert.True(result.HasErrors);
        Assert.Same(StoryboardDocument.Empty, result.Document);
    }

    [Fact]
    public void Parse_TooManyBlocksOrBeats_StopsWithAnError()
    {
        var blocks = string.Concat(Enumerable.Range(1, StoryboardLimits.MaxBlocks + 2).Select(i => $"SLIDE {i} – S\n"));
        var beats = "SLIDE 1 – A\nNOTES:\n" + string.Concat(Enumerable.Range(1, StoryboardLimits.MaxBeats + 1).Select(i => $"BEAT {i}\nSAY: x\n"));

        var many = StoryboardParser.Parse(blocks);
        var busy = StoryboardParser.Parse(beats);

        Assert.Equal(StoryboardLimits.MaxBlocks, many.Document.Slides.Count);
        Assert.Contains(many.Issues, issue => issue.Message.Contains("slide and scene blocks", StringComparison.Ordinal));
        Assert.Equal(StoryboardLimits.MaxBeats, busy.Document.Slides[0].Notes!.Beats.Count);
        Assert.Contains(busy.Issues, issue => issue.Message.Contains("beats", StringComparison.Ordinal));
    }

    [Fact]
    public void Parse_VideoStoryboard_KeepsEveryHeaderFieldAndScenes()
    {
        var result = StoryboardParser.Parse("""
            VIDEO
            Length: about 4 minutes
            Intro: A 10-second hook
            SLIDE 3
            SHOW: The bars grow one by one.
            SPECIAL: Slow down
            SLIDE 5
            SPECIAL: Skip in video
            SCENE after SLIDE 8 – Customer story
            SHOW: A customer at a laptop
            SAY: Meet Dana.
            CAMERA: wide
            just text
            """);

        Assert.Equal(StoryboardKind.Video, result.Document.Kind);
        Assert.Equal("about 4 minutes", result.Document.Field("Length"));
        Assert.Equal(["Slow down", "Skip in video"], result.Document.Slides.Select(slide => slide.Video!.Special));
        Assert.Equal("The bars grow one by one.", result.Document.Slides[0].Video!.Show);
        var scene = Assert.Single(result.Document.Scenes);
        Assert.Equal((ScenePlacement.After, 8, "Customer story", "Meet Dana."), (scene.Placement, scene.Slide, scene.Title, scene.Say));
        Assert.Equal("wide just text", scene.Fields.Single(field => field.Label == "CAMERA").Text);
        Assert.Equal([IssueCodes.StoryboardUnknownLabel], result.Issues.Select(issue => issue.Code));
    }

    [Fact]
    public void Parse_NarrationAndSceneBefore_AreRead()
    {
        var result = StoryboardParser.Parse("NARRATION\nVoice note: calm\nSCENE before SLIDE 1\nloose\nSAY: Welcome.\n");

        Assert.Equal(StoryboardKind.Narration, result.Document.Kind);
        Assert.Equal("calm", result.Document.Field("voice note"));
        Assert.Equal(ScenePlacement.Before, result.Document.Scenes[0].Placement);
        Assert.Equal(string.Empty, result.Document.Scenes[0].Fields[0].Label);
    }

    [Fact]
    public void Parse_SectionsSwitchBackAndForth_FieldsLandWhereTheyBelong()
    {
        var slide = Single("""
            SLIDE 1 – A
            NOTES: Opening words.
            BEAT 1
            SAY: one
            SHOW: a box
            LAYOUT: Chart
            VIDEO: a doodle
            HIGHLIGHT: growth
            SAY: closing words
            IMAGE: logo
            """);

        Assert.Equal("Opening words. closing words", slide.Notes!.Say);
        var beat = Assert.Single(slide.Notes.Beats);
        Assert.Null(beat.On);
        Assert.Equal(("one", "a box"), (beat.Say, beat.Fields.Single().Text));
        Assert.Null(beat.Highlight);
        Assert.Equal("Chart", slide.Layout);
        Assert.Equal(("a doodle", "growth"), (slide.Video!.Show, slide.Video.Highlight));
        Assert.Equal(ImagePosition.Auto, slide.Images[0].Position);
    }

    [Theory]
    [InlineData("title", ElementKind.Title, "title", "title")]
    [InlineData("chart", ElementKind.Chart, "chart1", "chart1")]
    [InlineData("chart 2 > Q3", ElementKind.Chart, "chart2>Q3", "chart2")]
    [InlineData("table › Ontario", ElementKind.Table, "table1>Ontario", "table1")]
    [InlineData("point 2", ElementKind.Point, "point2", "point2")]
    [InlineData("Point3", ElementKind.Point, "point3", "point3")]
    [InlineData("warehouse", ElementKind.Image, "warehouse", "warehouse")]
    [InlineData("box › API Gateway", ElementKind.Box, "box>API Gateway", "box>API Gateway")]
    [InlineData("arrow › Portal -> API Gateway", ElementKind.Arrow, "arrow>Portal>API Gateway", "arrow>Portal>API Gateway")]
    public void ElementRef_TryParse_ReadsEveryForm(string text, ElementKind kind, string id, string element)
    {
        Assert.True(ElementRef.TryParse(text, out var reference, out var error));
        Assert.Null(error);
        Assert.Equal((kind, id, element), (reference!.Kind, reference.Id, reference.ElementId));
    }

    [Theory]
    [InlineData("")]
    [InlineData("a → b")]
    [InlineData("warehouse › left")]
    public void ElementRef_TryParse_RefusesWhatIsNoPart(string text) => Assert.False(ElementRef.TryParse(text, out _, out _));

    [Fact]
    public void DataRef_ToString_WritesTheCanonicalForm()
    {
        Assert.True(DataRef.TryParse("Budget > Budget: Quarter, Planned", 4, out var data, out _));
        Assert.Equal(("Budget › Budget: Quarter, Planned", 4), (data!.ToString(), data.Line));
    }

    private static StoryboardSlide Single(string text)
    {
        var result = StoryboardParser.Parse(text);
        Assert.DoesNotContain(result.Issues, issue => issue.Severity == IssueSeverity.Error);
        return Assert.Single(result.Document.Slides);
    }
}
