using NeuRail.Core.Artifacts;
using NeuRail.Core.Data;
using NeuRail.Core.Rendering.Doodle;
using NeuRail.Core.Storyboards;
using NeuRail.Core.Validation;
using NeuRail.TestKit;
using NeuRail.Widgets.Media.Doodle;
using NeuRail.Widgets.Media.Shared;

namespace NeuRail.Widgets.Tests.Media;

/// <summary>
/// Doodle Video's plan stage (M13.2 plan §5): the scene list, beats and their matching, grouping, layout, strokes for
/// each kind of part, the built-in doodles, and reading the deck package's pieces.
/// </summary>
public sealed class DoodlePlanningTests
{
    private const string VideoStoryboard = """
        VIDEO
        Length: about 4 minutes
        Intro: A 10-second hook – "What if every order reached the ERP in seconds?"
        Outro: Thank-you card with the logo

        SLIDE 3
        SHOW: The bars grow one by one, then a big arrow points at Q3.
        SPECIAL: Slow down

        SLIDE 5
        SPECIAL: Skip in video

        SCENE after SLIDE 4 – Why it matters
        SAY: For customers, this means faster delivery and 20% fewer mistakes.
        SHOW: A happy customer holding a parcel.

        SCENE before SLIDE 1 – Cold open
        SAY: Hello.
        """;

    private readonly MemoryArtifactStore _artifacts = new();
    private readonly DeckFindings _findings = new([]);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void Build_VideoStoryboard_OrdersIntroScenesSlidesAndOutroAndSkips()
    {
        var video = StoryboardParser.Parse(VideoStoryboard).Document;

        var scenes = Build(video);

        Assert.Equal(["scene-intro", "scene-01-before-1", "scene-01", "scene-02", "scene-03", "scene-04", "scene-04-after-1", "scene-outro"], scenes.Select(scene => scene.Id));
        var intro = scenes[0];
        Assert.Equal(("What if every order reached the ERP in seconds?", "A 10-second hook"), (intro.Beats.Single().Spoken, intro.Show));
        var revenue = scenes[4];
        Assert.True(revenue.Special.SlowDown);
        Assert.StartsWith("The bars grow", revenue.Show, StringComparison.Ordinal);
        Assert.False(revenue.SplitSentences);
        Assert.Equal("For customers, this means faster delivery and twenty percent fewer mistakes.", scenes[6].Beats.Single().Spoken);
        Assert.Equal("A happy customer holding a parcel.", scenes[6].Show);
        Assert.Null(scenes[^1].Beats.FirstOrDefault());
        Assert.Equal(("intro", "scene", "title", "bullets", "chart", "pivot", "outro"), (scenes[0].SampleKind, scenes[1].SampleKind, scenes[2].SampleKind, scenes[3].SampleKind, scenes[4].SampleKind, scenes[5].SampleKind, scenes[^1].SampleKind));
        Assert.Empty(_findings.Issues);
    }

    [Fact]
    public void Build_SlideOrSceneTheDeckLacks_IsAnError()
    {
        var video = StoryboardParser.Parse("VIDEO\nSLIDE 9\nSPECIAL: Slow down\n\nSCENE after SLIDE 12 – Extra\nSAY: Hi.\n").Document;

        var scenes = Build(video);

        Assert.Equal(5, scenes.Count);
        Assert.Equal([IssueCodes.VideoSlideMissing, IssueCodes.VideoSlideMissing], _findings.Issues.Select(found => found.Issue.Code));
        Assert.Contains("1–5", _findings.Issues[0].Issue.Recommendation, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_UnknownSpecialAndDeckHints_WarnsAndMergesFirstWins()
    {
        var manifest = DoodleDeck.Manifest() with { Slides = [DoodleDeck.Manifest().Slides[0] with { Video = new DeckVideo { Special = ["Pause after", "Wobble"], Show = "deck show" } }] };
        var video = StoryboardParser.Parse("VIDEO\nSLIDE 1\nSHOW: storyboard show\nSPECIAL: Hold 2 seconds\n").Document;

        var scene = Assert.Single(new SceneListBuilder(_findings).Build(manifest, video, new VideoHeader(null, null, null)));

        Assert.Equal(("storyboard show", 2.0, true), (scene.Show, scene.Special.HoldSeconds, scene.Special.PauseAfter));
        var warning = Assert.Single(_findings.Issues).Issue;
        Assert.Equal(IssueCodes.UnknownSpecial, warning.Code);
        Assert.Contains("Wobble", warning.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Thank-you card", null, "Thank-you card")]
    [InlineData("\"Thanks for watching\"", "Thanks for watching", null)]
    [InlineData("Logo – “See you soon”", "See you soon", "Logo")]
    public void SplitBookend_Line_SeparatesSayAndShow(string text, string? say, string? show) =>
        Assert.Equal((say, show), SceneListBuilder.SplitBookend(text));

    [Fact]
    public async Task Plan_SlideWithSentences_MatchesEachSentenceToItsPartAsADecision()
    {
        var scene = Build(null)[1];

        var draft = await Planner().PlanAsync(scene, "Q3 update", Token);

        Assert.Equal([["title", "point1"], ["point2"], []], draft.Beats.Select(beat => beat.Draw));
        Assert.Equal(["point1", "point2", "point2"], draft.Beats.Select(beat => beat.Target));
        var decisions = _findings.Inferences.Values.SelectMany(list => list).ToList();
        Assert.Equal(["scene-02.beat-1", "scene-02.beat-2", "scene-02.beat-3"], decisions.Select(inference => inference.Subject));
        Assert.All(decisions, inference => Assert.Equal(ScenePlanner.MatchKind, inference.Kind));
        Assert.Equal(0.2, decisions[2].Confidence);
        Assert.Equal([DoodleElementKind.Text, DoodleElementKind.Text, DoodleElementKind.Text], draft.Elements.Select(element => element.Kind));
        Assert.StartsWith("- ", draft.Elements[1].Lines[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Plan_CorrectedMatch_DrawsTheCorrectedPart()
    {
        var scene = Build(null)[1];
        var first = await Planner().PlanAsync(scene, "Q3 update", Token);
        var inference = _findings.Inferences["scene-02.beat-1"].Single();
        var findings = new DeckFindings([new Override("scene-02.beat-1", ScenePlanner.MatchKind, OverrideAction.Choose, inference.Anchor!) { Value = "point2" }]);

        var draft = await new ScenePlanner(null, findings, simplified: false).PlanAsync(scene, "Q3 update", Token);

        Assert.Equal("point1", first.Beats[0].Target);
        Assert.Equal("point2", draft.Beats[0].Target);
        Assert.Single(findings.Applied);
    }

    [Fact]
    public async Task Plan_ChartWithBeats_DrawsBarsInMentionOrderWithTheHighlightInAccentAndTheShowDoodle()
    {
        var package = await DoodleDeck.KeepAsync(_artifacts);
        var scene = Build(null)[2] with { Beats = [new PlannedBeat("chart › Q3", "Q3 beat Q1 easily."), new PlannedBeat("nowhere", "Then more.")] };

        var draft = await Planner(package).PlanAsync(scene, "Q3 update", Token);

        Assert.Equal([["title", "chart1"], ["show"]], draft.Beats.Select(beat => beat.Draw));
        Assert.Equal(IssueCodes.BeatTargetMissing, Assert.Single(_findings.Issues).Issue.Code);
        var chart = draft.Elements.Single(element => element.Id == "chart1");
        var categories = chart.Labels.Where(label => label.Text.StartsWith('Q')).ToList();
        Assert.Equal(["Q3", "Q1", "Q2", "Q4"], categories.Select(label => label.Text));
        Assert.Equal(DoodleInk.Accent, categories[0].Ink);
        Assert.Contains(chart.Labels, label => label.Text == "15");
        Assert.Contains(chart.Strokes, stroke => stroke.Hatch && stroke.Ink == DoodleInk.Accent);
        var doodle = draft.Elements.Single(element => element.Id == "show");
        Assert.Equal((DoodleElementKind.Path, 190.0), (doodle.Kind, doodle.Bounds.W));
    }

    [Fact]
    public async Task Plan_PivotNamedInKeyMessage_DrawsThoseRowsAndOtherwiseTotals()
    {
        var package = await DoodleDeck.KeepAsync(_artifacts);
        var scene = Build(null)[3];

        var named = await Planner(package).PlanAsync(scene, "Q3 update", Token);
        var totals = await Planner(package).PlanAsync(scene with { Source = scene.Source! with { KeyMessage = null } }, "Q3 update", Token);

        var table = named.Elements.Single(element => element.Id == "table1");
        Assert.Equal(["Region", "Online", "Store", "Ontario", "120", "80"], table.Labels.Select(label => label.Text));
        var chart = totals.Elements.Single(element => element.Id == "table1");
        Assert.Equal(["200", "Ontario", "185", "Quebec"], chart.Labels.Select(label => label.Text).Where(text => text is "Ontario" or "Quebec" or "200" or "185"));
        Assert.Equal([IssueCodes.PivotReduced, IssueCodes.PivotReduced], _findings.Issues.Select(found => found.Issue.Code));
    }

    [Fact]
    public async Task Plan_PictureKept_IsFittedWithoutStretching()
    {
        var package = await DoodleDeck.KeepAsync(_artifacts);
        var scene = Build(null)[4];

        var draft = await Planner(package).PlanAsync(scene, "Q3 update", Token);

        var picture = draft.Elements.Single(element => element.Id == "warehouse");
        Assert.Equal(DoodleElementKind.Image, picture.Kind);
        Assert.Equal(2.0, Math.Round(picture.Bounds.W / picture.Bounds.H, 3));
        Assert.Equal("image/png", picture.Image!.MediaType);
    }

    [Fact]
    public async Task Plan_NoPackagePieces_FallsBackToOutlinesAndLetters()
    {
        var package = await DoodleDeck.KeepAsync(_artifacts, pieces: false);
        var scenes = Build(null);

        var chart = await Planner(package).PlanAsync(scenes[2], "Q3 update", Token);
        var table = await Planner(package).PlanAsync(scenes[3], "Q3 update", Token);
        var picture = await Planner(package).PlanAsync(scenes[4], "Q3 update", Token);

        Assert.Equal(["Q1", "Q2", "Q3", "Q4"], chart.Elements.Single(element => element.Id == "chart1").Labels.Where(label => label.Text.StartsWith('Q')).Select(label => label.Text).Order());
        Assert.Equal(["Table"], table.Elements.Single(element => element.Id == "table1").Lines);
        var lettered = picture.Elements.Single(element => element.Id == "warehouse");
        Assert.Equal((DoodleElementKind.Text, "warehouse"), (lettered.Kind, lettered.Lines[0]));
        Assert.Single(lettered.Strokes);
    }

    [Fact]
    public async Task Plan_ManyPoints_GroupsTheTrailingOnesAndResolvesTheirOn()
    {
        var points = Enumerable.Range(1, 9).Select(number => DoodleDeck.Point(number, $"Point number {number}")).ToList();
        var slide = DoodleDeck.Slide(1, "Many", points, new DeckNotes([new DeckBeat("point1", "One", "One"), new DeckBeat("point8", "Eight", "Eight")], true));
        var scene = new SceneListBuilder(_findings).Build(DoodleDeck.Manifest() with { Slides = [slide] }, null, new VideoHeader(null, null, null)).Single();

        var draft = await Planner().PlanAsync(scene, "Q3 update", Token);

        Assert.Equal(7, draft.Elements.Count);
        Assert.Equal("points", draft.Elements[^1].Id);
        Assert.Equal(["title", "point1"], draft.Beats[0].Draw);
        Assert.Equal("points", draft.Beats[1].Draw[0]);
        Assert.Equal(IssueCodes.ElementsGrouped, Assert.Single(_findings.Issues).Issue.Code);
    }

    [Fact]
    public async Task Plan_BoundsOnEveryPart_PlacesThemOnTheBoard()
    {
        var slide = DoodleDeck.Slide(1, "Placed", [], DoodleDeck.Say("Hi")) with
        {
            Elements = [new DeckElement("title", "text") { Text = "Placed", Bounds = new DeckBounds(0.1, 0.05, 0.8, 0.1) }, DoodleDeck.Point(1, "A point") with { Bounds = new DeckBounds(0.5, 0.5, 2, 0.25) }],
        };
        var scene = new SceneListBuilder(_findings).Build(DoodleDeck.Manifest() with { Slides = [slide] }, null, new VideoHeader(null, null, null)).Single();

        var draft = await Planner().PlanAsync(scene, "Q3 update", Token);

        Assert.Equal(new DoodleBox(192, 54, 1536, 108), draft.Elements[0].Bounds);
        Assert.Equal(new DoodleBox(960, 540, 1920, 270), draft.Elements[1].Bounds);
    }

    [Fact]
    public async Task Plan_Bookends_DrawADoodleOrLetterTheShow()
    {
        var video = StoryboardParser.Parse(VideoStoryboard).Document;
        var scenes = Build(video);

        var intro = await Planner().PlanAsync(scenes[0], "Q3 update", Token);
        var extra = await Planner().PlanAsync(scenes[6], "Q3 update", Token);
        var outro = await Planner().PlanAsync(scenes[^1], "Q3 update", Token);
        var cold = await Planner().PlanAsync(scenes[1], "Q3 update", Token);

        Assert.Equal(["A 10-second hook"], intro.Elements.Single().Lines);
        Assert.Equal(["caption", "show"], extra.Elements.Select(element => element.Id));
        Assert.Equal(["Why it matters"], extra.Elements[0].Lines);
        Assert.Equal(["Thank-you card with the logo"], outro.Elements.Single().Lines);
        Assert.Equal(["Cold open"], cold.Elements.Single().Lines);
        Assert.Equal([IssueCodes.DoodleLettered, IssueCodes.DoodleLettered], _findings.Issues.Select(found => found.Issue.Code));
        var empty = await Planner().PlanAsync(new PlannedScene("scene-intro", SceneKind.Intro, null, "Intro"), "Deck title", Token);
        Assert.Equal(["Deck title"], empty.Elements.Single().Lines);
        Assert.Equal([["caption"]], empty.Beats.Select(beat => beat.Draw));
    }

    [Fact]
    public async Task Plan_SlideShowWithoutADoodle_IsAnInfo()
    {
        var scene = Build(null)[0] with { Show = "Something abstract" };

        await Planner().PlanAsync(scene, "Q3 update", Token);

        Assert.Equal(IssueCodes.DoodleLettered, Assert.Single(_findings.Issues).Issue.Code);
    }

    [Theory]
    [InlineData("A rising arrow over Q3", "arrow-up")]
    [InlineData("A happy customer holding a parcel", "person")]
    [InlineData("Deadline in 2 days", "clock")]
    [InlineData("Our ERP database", "database")]
    [InlineData("Wobbly things", null)]
    [InlineData("", null)]
    public void Pick_Show_ChoosesByTheFirstKeyword(string show, string? doodle) => Assert.Equal(doodle, DoodleLibrary.Pick(show));

    [Fact]
    public void Shape_EveryDoodle_HasStrokesInsideTheUnitBox()
    {
        Assert.Equal(16, DoodleLibrary.Names.Count);
        foreach (var name in DoodleLibrary.Names)
        {
            var shape = DoodleLibrary.Shape(name);
            Assert.NotEmpty(shape);
            Assert.All(shape.SelectMany(stroke => stroke.Points), point => Assert.True(point.X is >= 0 and <= 1 && point.Y is >= 0 and <= 1, name));
        }

        Assert.Empty(DoodleLibrary.Shape("nope"));
    }

    [Fact]
    public void Element_Charts_DrawEachKind()
    {
        var box = new DoodleBox(0, 0, 1000, 600);
        var single = DoodleDeck.Revenue with { Series = [DoodleDeck.Revenue.Series[0]] };

        var bars = DoodleShapes.Element(Chart(single, "bar"), box, [], simplified: false);
        var line = DoodleShapes.Element(Chart(single, "line"), box, [], simplified: false);
        var pie = DoodleShapes.Element(Chart(single, "pie"), box, ["Q4"], simplified: false);
        var empty = DoodleShapes.Element(Chart(single with { Series = [new ChartSeries("x", [0m, null])] }, "donut"), box, [], simplified: false);

        Assert.Equal(4, bars.Strokes.Count(stroke => stroke.Closed));
        Assert.Contains(bars.Labels, label => label.Anchor == DoodleAnchor.End && label.Text == "Q1");
        Assert.Contains(line.Strokes, stroke => !stroke.Closed && stroke.Points.Count == 4 && stroke.Ink == DoodleInk.Accent);
        Assert.Equal(4, pie.Strokes.Count);
        Assert.StartsWith("Q4 ", pie.Labels[0].Text, StringComparison.Ordinal);
        Assert.Empty(empty.Strokes);
    }

    [Fact]
    public void Element_TextAndSimplified_WrapsShrinksAndThinsPoints()
    {
        var box = new DoodleBox(0, 0, 400, 120);
        var text = string.Join(' ', Enumerable.Repeat("planning", 40));

        var lettered = DoodleShapes.Element(new ScenePart("caption", "text") { Text = text }, box, [], simplified: false);
        var chart = DoodleShapes.Element(Chart(DoodleDeck.Revenue, "pie"), new DoodleBox(0, 0, 1000, 600), [], simplified: true);

        Assert.True(lettered.FontSize < 80);
        Assert.EndsWith("…", lettered.Lines[^1], StringComparison.Ordinal);
        Assert.True(lettered.Lines.Count * lettered.LineHeight <= box.H + lettered.LineHeight);
        Assert.All(chart.Strokes, stroke => Assert.False(stroke.Hatch));
    }

    [Fact]
    public void Wrap_LongWordAndBreaks_CutsAndKeepsLines()
    {
        var lines = DoodleShapes.Wrap("one two\nsupercalifragilisticexpialidocious", 100, 20);

        Assert.Equal(["one two", "supercali"], lines.Take(2));
    }

    [Fact]
    public void PictureSize_PngJpegAndOther_ReadsTheHeader()
    {
        Assert.Equal((400, 200), PictureHeader.Size(DoodleDeck.Png(400, 200)));
        Assert.Equal((640, 480), PictureHeader.Size(DoodleDeck.Jpeg(640, 480)));
        Assert.Null(PictureHeader.Size("GIF89a"u8));
        Assert.Null(PictureHeader.Size(new byte[] { 0xFF, 0xD8, 0x00, 0x00, 0, 0, 0, 0, 0, 0, 0, 0 }));
        Assert.Null(PictureHeader.Size(DoodleDeck.Png(400, 200)[..20]));
        Assert.Null(PictureHeader.Size(DoodleDeck.Png(0, 200)));
        Assert.Null(PictureHeader.Size(DoodleDeck.Jpeg(0, 10)));
        Assert.True(PictureHeader.IsPng(DoodleDeck.Png(1, 1)));
        Assert.False(PictureHeader.IsPng(DoodleDeck.Jpeg(1, 1)));
        var box = new DoodleBox(0, 0, 100, 100);
        Assert.Equal(box, DoodleShapes.Element(new ScenePart("p", "image") { Picture = new DoodleImage("image/gif", "GIF89a"u8.ToArray()) }, box, [], false).Bounds);
    }

    [Fact]
    public async Task Reader_BadOrMissingPieces_GivesNull()
    {
        var bad = await _artifacts.PutAsync(ArtifactDraft.Text(ArtifactFolder.Packages, DeckPackage.PieceSubject("d", "s01-chart1"), "data", "{not json"), Token);
        var package = new DeckPackage("S", "d.pptx", "d", DoodleDeck.Manifest()) { Pieces = [bad!, bad! with { Subject = DeckPackage.PieceSubject("d", "big"), Kind = "asset", Size = DeckReader.MaxPictureBytes + 1 }] };
        var reader = new DeckReader(package, _artifacts);

        Assert.Null(await reader.ChartAsync(new DeckElement("chart1", "chart") { Data = "s01-chart1" }, Token));
        Assert.Null(await reader.TableAsync(new DeckElement("table1", "table") { Data = "missing" }, Token));
        Assert.Null(await reader.ChartAsync(new DeckElement("chart1", "chart"), Token));
        Assert.Null(await reader.PictureAsync(new DeckElement("big", "image") { File = "big" }, Token));
        Assert.Null(await reader.PictureAsync(new DeckElement("x", "image"), Token));
    }

    [Fact]
    public async Task Plan_SlideWithoutTitlePartOrTexts_UsesItsTitleAndCutsExtraParts()
    {
        var images = Enumerable.Range(1, 8).Select(number => new DeckElement($"img{number}", "image") { File = $"img{number}" });
        var slide = new DeckSlide(1, "Gallery", "Blank", [new DeckElement("point1", "bullet"), new DeckElement("chart1", "chart"), .. images], DoodleDeck.Say("Pictures."));
        var scene = new SceneListBuilder(_findings).Build(DoodleDeck.Manifest() with { Slides = [slide] }, null, new VideoHeader(null, null, null)).Single();

        var draft = await Planner().PlanAsync(scene, "Q3 update", Token);

        Assert.Equal(ScenePlanner.MaxParts, draft.Elements.Count);
        Assert.Equal(["Gallery"], draft.Elements[0].Lines);
        Assert.DoesNotContain(draft.Elements.Single(element => element.Id == "chart1").Labels, label => label.Text.StartsWith('Q'));
    }

    [Fact]
    public async Task Plan_TableWithMoneyTotalsAndText_SumsTheNumbersItReads()
    {
        var table = new System.Text.Json.Nodes.JsonObject
        {
            ["header"] = new System.Text.Json.Nodes.JsonArray("Region", "Q1", "Q2"),
            ["rows"] = new System.Text.Json.Nodes.JsonArray(
                new System.Text.Json.Nodes.JsonArray("West", "$1,200", "300"),
                new System.Text.Json.Nodes.JsonArray("East", "n/a", "-"),
                new System.Text.Json.Nodes.JsonArray("X"),
                new System.Text.Json.Nodes.JsonArray("Grand total", "1", "1")),
        };
        var piece = await _artifacts.PutAsync(ArtifactDraft.Json(ArtifactFolder.Packages, DeckPackage.PieceSubject("t", "s01-table1"), "data", table), Token);
        var package = new DeckPackage("S", "t.pptx", "t", DoodleDeck.Manifest()) { Pieces = [piece!] };
        var slide = DoodleDeck.Slide(1, "Sales", [new DeckElement("table1", "table") { Data = "s01-table1" }], DoodleDeck.Say("Sales."));
        var scene = new SceneListBuilder(_findings).Build(DoodleDeck.Manifest() with { Slides = [slide] }, null, new VideoHeader(null, null, null)).Single() with { };

        var draft = await Planner(package).PlanAsync(scene, "Q3 update", Token);

        var chart = draft.Elements.Single(element => element.Id == "table1");
        Assert.Contains(chart.Labels, label => label.Text == "West");
        Assert.Contains(chart.Labels, label => label.Text == "East");
        Assert.DoesNotContain(chart.Labels, label => label.Text.Contains("total", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ReadChart_OddJson_FallsBackPieceByPiece()
    {
        var json = (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse("""
            {"kind": "spiral", "title": 7, "labels": [1, "Q2", null], "series": [{"name": null, "values": [1, "x", null, 2.5]}, "not a series"]}
            """)!;

        var chart = DeckReader.ReadChart(json);
        var empty = DeckReader.ReadChart([]);

        Assert.Equal((ChartKind.Bar, "7"), (chart.Kind, chart.Title));
        Assert.Equal(["1", "Q2", ""], chart.Labels);
        var series = Assert.Single(chart.Series);
        Assert.Equal(string.Empty, series.Name);
        Assert.Equal([1m, null, null, 2.5m], series.Values);
        Assert.Equal((ChartKind.Bar, 0, 0, ""), (empty.Kind, empty.Labels.Count, empty.Series.Count, empty.XLabel));
        Assert.Equal(ChartKind.Line, DeckReader.ReadChart(new System.Text.Json.Nodes.JsonObject { ["kind"] = "line" }).Kind);
    }

    [Fact]
    public async Task Reader_PieceLargerThanItSaysOrGone_GivesNull()
    {
        var big = await _artifacts.PutAsync(new ArtifactDraft(ArtifactFolder.Packages, DeckPackage.PieceSubject("d", "photo"), "asset", "image/png", new byte[DeckReader.MaxPictureBytes + 10]), Token);
        var package = new DeckPackage("S", "d.pptx", "d", DoodleDeck.Manifest())
        {
            Pieces = [big! with { Size = 10 }, big! with { Id = "gone", Subject = DeckPackage.PieceSubject("d", "s01-chart1"), Kind = "data", Size = 10 }],
        };
        var reader = new DeckReader(package, new GoneStore(_artifacts));

        Assert.Null(await reader.PictureAsync(new DeckElement("photo", "image") { File = "photo" }, Token));
        Assert.Null(await reader.ChartAsync(new DeckElement("chart1", "chart") { Data = "s01-chart1" }, Token));
    }

    private static ScenePart Chart(ChartSpec spec, string type) =>
        new("chart1", "chart") { Chart = spec, Element = new DeckElement("chart1", "chart") { ChartType = type, Highlight = ["Q2"] } };

    private ScenePlanner Planner(DeckPackage? package = null) => new(package is null ? null : new DeckReader(package, _artifacts), _findings, simplified: false);

    private List<PlannedScene> Build(StoryboardDocument? video)
    {
        var issues = new List<ValidationIssue>();
        var header = video is null ? new VideoHeader(null, null, null) : VideoInstructions.Header(video, issues);
        return new SceneListBuilder(_findings).Build(DoodleDeck.Manifest(), video, header);
    }

    // An artifact store that has lost the artifact "gone".
    private sealed class GoneStore(MemoryArtifactStore inner) : IArtifactStore
    {
        public Task<ArtifactRef?> TryGetAsync(ArtifactKey key, CancellationToken cancellationToken) => inner.TryGetAsync(key, cancellationToken);

        public Task<ArtifactRef?> PutAsync(ArtifactDraft draft, CancellationToken cancellationToken) => inner.PutAsync(draft, cancellationToken);

        public Task<Stream> OpenReadAsync(ArtifactRef artifact, CancellationToken cancellationToken) =>
            artifact.Id == "gone" ? throw new FileNotFoundException("gone") : inner.OpenReadAsync(artifact, cancellationToken);

        public Task<IReadOnlyList<ArtifactRef>> ListAsync(ArtifactQuery query, CancellationToken cancellationToken) => inner.ListAsync(query, cancellationToken);
    }
}
