using System.Text;
using NeuRail.Core.Services;
using NeuRail.Core.Storyboards;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.TestKit.Media;
using NeuRail.Widgets.Media.Narration;
using NeuRail.Widgets.Media.Shared;

namespace NeuRail.Widgets.Tests.Media;

/// <summary>Audio Narration's pure parts (M13.3): MP3 frames and joins, ID3 chapters, ranges, speech rules, tables, clean-up, summary and transcript.</summary>
public sealed class NarrationHelpersTests
{
    private static readonly string[] Body = ["Visits went well and the team kept to plan.", "Costs stayed close to the budget all quarter.", "Response times improved in every region.", "The vans were serviced twice."];

    [Fact]
    public void Mp3Read_SkipsTagsAndAnInfoFrame()
    {
        var frames = FakeAudioEncoder.Silence(Mp3Format.Final, TimeSpan.FromSeconds(1));
        var info = FakeAudioEncoder.Silence(Mp3Format.Final, TimeSpan.FromMilliseconds(1));
        "Info"u8.CopyTo(info.AsSpan(4 + 17));
        var tag = Id3Writer.Write("T", null, []);
        byte[] file = [.. tag, .. info, .. frames, .. "TAG"u8, .. new byte[125]];

        var audio = Mp3File.Read(file);

        Assert.Equal((39, 44100, 1152, 1), (audio.FrameCount, audio.SampleRate, audio.SamplesPerFrame, audio.Channels));
        Assert.Equal(frames.Length, audio.Frames.Length);
        Assert.InRange(audio.Duration.TotalSeconds, 1, 1.03);
    }

    [Fact]
    public void Mp3Read_Garbage_Throws()
    {
        var error = Assert.Throws<WidgetException>(() => Mp3File.Read("not an mp3 at all"u8.ToArray()));

        Assert.Contains("isn't an MPEG audio frame", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Mp3Header_ReadsMpeg2Mono()
    {
        var header = Mp3File.Header(Mp3File.HeaderBytes(22050, 48, mono: true));

        Assert.Equal(new Mp3File.FrameHeader(156, 22050, 576, 1, false, false), header);
    }

    [Fact]
    public void Mp3Join_JoinsFramesAndKeepsEachPart()
    {
        var one = FakeAudioEncoder.Silence(Mp3Format.Draft, TimeSpan.FromSeconds(1));
        var two = FakeAudioEncoder.Silence(Mp3Format.Draft, TimeSpan.FromSeconds(2));

        var (joined, parts) = Mp3File.Join([one, two]);

        Assert.Equal(one.Length + two.Length, joined.Frames.Length);
        Assert.Equal(parts[0].FrameCount + parts[1].FrameCount, joined.FrameCount);
        Assert.InRange(parts[1].Duration.TotalSeconds, 2, 2.03);
    }

    [Fact]
    public void Mp3Join_DifferentFormats_Throws()
    {
        var error = Assert.Throws<WidgetException>(() => Mp3File.Join([FakeAudioEncoder.Silence(Mp3Format.Draft, TimeSpan.FromSeconds(1)), FakeAudioEncoder.Silence(Mp3Format.Final, TimeSpan.FromSeconds(1))]));

        Assert.Contains("different formats", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Id3Write_WritesTitleAuthorTableOfContentsAndChapters()
    {
        var tag = Id3Writer.Write("Report", "Ops", [new Id3Chapter("One", TimeSpan.Zero, TimeSpan.FromSeconds(2.5)), new Id3Chapter("Two", TimeSpan.FromSeconds(2.5), TimeSpan.FromSeconds(4))]);

        Assert.Equal("ID3"u8.ToArray(), tag[..3]);
        Assert.Equal((3, 0), (tag[3], tag[4]));
        var size = (tag[6] << 21) | (tag[7] << 14) | (tag[8] << 7) | tag[9];
        Assert.Equal(tag.Length - 10, size);
        var text = Encoding.Latin1.GetString(tag);
        foreach (var frame in new[] { "TIT2", "TPE1", "TCON", "TSSE", "CTOC", "CHAP" })
        {
            Assert.Contains(frame, text, StringComparison.Ordinal);
        }

        var chap = text.LastIndexOf("CHAP", StringComparison.Ordinal);
        var body = tag.AsSpan(chap + 10);
        Assert.Equal("ch2\0"u8.ToArray(), body[..4].ToArray());
        Assert.Equal(2500u, System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(body[4..]));
        Assert.Equal(4000u, System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(body[8..]));
        Assert.Equal(uint.MaxValue, System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(body[12..]));
    }

    [Theory]
    [InlineData("slides 3-6", "Slides", "slides 3-6")]
    [InlineData("Pages: 1–10, 12", "Pages", "pages 1-10, 12")]
    [InlineData("chapter 2", "Chapters", "chapters 2")]
    public void RangeTryParse_ReadsUnitsAndSpans(string text, string unit, string written)
    {
        Assert.True(NarrationRange.TryParse(text, out var range));

        Assert.Equal((unit, written), (range!.Unit.ToString(), range.ToString()));
    }

    [Theory]
    [InlineData("verses 1-2")]
    [InlineData("pages 9-3")]
    [InlineData("pages 0")]
    [InlineData("slides 1-99999")]
    public void RangeTryParse_RejectsBadRanges(string text) => Assert.False(NarrationRange.TryParse(text, out _));

    [Fact]
    public void RangeTryParse_EmptyIsEverything()
    {
        Assert.True(NarrationRange.TryParse("  ", out var range));

        Assert.Null(range);
    }

    [Fact]
    public void Sentences_KeepsAbbreviationsTogether()
    {
        var sentences = NarrationSpeech.Sentences("Dr. Smith met e.g. the team at 3.5 sites. Then they left! Did it work?");

        Assert.Equal(["Dr. Smith met e.g. the team at 3.5 sites.", "Then they left!", "Did it work?"], sentences);
    }

    [Fact]
    public void Spoken_SpellsInitialismsButNotWordsOrRomanNumerals()
    {
        Assert.Equal("The A W S bill rose in Phase II, said NASA.", NarrationSpeech.Spoken("The AWS bill rose in Phase II, said NASA.", "en"));
        Assert.Equal("Q three is twelve percent up.", NarrationSpeech.Spoken("Q3 is 12% up.", "en"));
        Assert.Equal("ALL CAPS HEADLINE HERE", NarrationSpeech.Spoken("ALL CAPS HEADLINE HERE", "en"));
    }

    [Fact]
    public void Narrated_DefinesAbbreviationsAndTurnsShortParenthesesIntoCommas()
    {
        Assert.Equal(["We use Enterprise Resource Planning, or ERP, every day."], NarrationSpeech.Narrated("We use Enterprise Resource Planning (ERP) every day."));
        Assert.Equal(["The van, the second one, arrived."], NarrationSpeech.Narrated("The van (the second one) arrived."));
    }

    [Fact]
    public void Narrated_SplitsLongSentences()
    {
        var sentence = "The northern region had the longest drive times of any region this year by far, and the team added a second van there to cut the waiting time for customers.";

        var said = NarrationSpeech.Narrated(sentence);

        Assert.Equal(2, said.Count);
        Assert.StartsWith("And the team added", said[1], StringComparison.Ordinal);
    }

    [Fact]
    public void TableDescribe_ComparesValuesAndGivesATrendOverTime()
    {
        IReadOnlyList<IReadOnlyList<string>> rows = [["Year", "Revenue"], ["2022", "$10M"], ["2023", "$12M"], ["2024", "$15M"]];

        var said = TableSpeech.Describe(rows, "Table 2: Revenue");

        Assert.Equal(["Table 2, Revenue, compares Revenue by Year: 2024 is highest at $15M, and 2022 lowest at $10M.", "Revenue rises from $10M in 2022 to $15M in 2024."], said);
    }

    [Fact]
    public void TableDescribe_TextOnlyTableListsItsRows()
    {
        IReadOnlyList<IReadOnlyList<string>> rows = [["Name", "Role"], ["Ana", "Lead"], ["Raj", "Driver"]];

        Assert.Equal(["The table lists 2 rows of Name and Role."], TableSpeech.Describe(rows, null));
    }

    [Fact]
    public void Clean_Pdf_DropsRunningHeadersPageNumbersAndFindsNumberedHeadings()
    {
        var pages = Enumerable.Range(1, 4).Select(page => $"[Page {page}]\nACME Field Report\n{(page == 1 ? "1. Introduction\n" : page == 3 ? "2. Results\n" : string.Empty)}{Body[page - 1]}\n{page}").ToList();

        var cleaned = DocumentCleaner.Clean(string.Join("\n", pages), "report.pdf");

        Assert.True(cleaned.HasPages);
        Assert.Equal(["1. Introduction", "2. Results"], cleaned.Chapters.Select(chapter => chapter.Title));
        Assert.DoesNotContain(cleaned.Chapters.SelectMany(chapter => chapter.Blocks), block => block.Text.Contains("ACME", StringComparison.Ordinal));
        Assert.Equal((4, 4), (cleaned.Counts.HeadersFooters, cleaned.Counts.PageNumbers));
        Assert.Equal([1, 2], cleaned.Chapters[0].Blocks.Select(block => block.Page).Distinct());
    }

    [Fact]
    public void Clean_Markdown_LeavesOutLinksFootnotesAndCodeButDescribesThem()
    {
        const string text = """
            # Guide

            ## Setup

            See [the site](https://example.com) for more.[^1] Visit www.example.org too.

            ```powershell
            dotnet run
            dotnet test
            ```

            ![A map of the regions](map.png)

            ![](spacer.png)

            [^1]: A footnote.
            """;

        var cleaned = DocumentCleaner.Clean(text, "guide.md");
        var described = 0;
        var units = DocumentScript.Units(cleaned.Chapters.Single(), ref described);

        Assert.Equal("Guide", cleaned.Title);
        Assert.Equal(["See the site for more.", "Visit too."], units[0].Sentences);
        Assert.Equal("Here the document shows a powershell code example of 2 lines.", units[1].Sentences[0]);
        Assert.Equal("A picture shows a map of the regions.", units[2].Sentences[0]);
        Assert.Equal(2, described);
        Assert.Equal(1, cleaned.Counts.Decorative);
        Assert.True(cleaned.Counts.Links >= 2);
    }

    [Fact]
    public void Clean_Pptx_MakesAChapterPerSlideFromItsNotes()
    {
        const string text = """
            ## Slide 1
            [title "Title 1"]
            Kickoff
            [Picture "Logo" 1,1 2x2]
            Speaker notes:
            Welcome everyone.

            ## Slide 2
            [title "Title 1"]
            Plan
            - Ship in May
            """;

        var cleaned = DocumentCleaner.Clean(text, "deck.pptx");

        Assert.True(cleaned.HasSlides);
        Assert.Equal([("Kickoff", 1), ("Plan", 2)], cleaned.Chapters.Select(chapter => (chapter.Title, chapter.Slide ?? 0)));
        Assert.Equal("Welcome everyone.", cleaned.Chapters[0].Blocks.Single(block => block.Kind == BlockKind.Paragraph).Text);
    }

    [Fact]
    public void Summarize_KeepsFirstSentencesWithinTheBudgetInOrder()
    {
        var units = new List<(string Title, IReadOnlyList<ScriptUnit> Units)>
        {
            ("Intro", [new ScriptUnit(["This report covers the year in field service work.", "It was written by the team.", "Nobody reads this sentence at all really."], true, BlockKind.Paragraph)]),
            ("Conclusion", [new ScriptUnit(["In summary, visits rose 20 percent this year.", "The vans helped a lot this year overall."], true, BlockKind.Paragraph)]),
        };

        var summary = DocumentScript.Summarize(units, 20);

        Assert.Equal(["This report covers the year in field service work."], summary[0].SelectMany(unit => unit.Sentences));
        Assert.Equal(["In summary, visits rose 20 percent this year."], summary[1].SelectMany(unit => unit.Sentences));
    }

    [Theory]
    [InlineData(6.0, 1000, 900)]
    [InlineData(null, 1000, 200)]
    [InlineData(null, 100000, 2250)]
    public void Budget_UsesTheTargetOrAFifth(double? minutes, int words, int expected) => Assert.Equal(expected, DocumentScript.Budget(minutes, words));

    [Fact]
    public void TranscriptWrite_ListsChaptersWithTimesAndWhatADraftLeftOut()
    {
        var one = new ScriptChapter(1, "Start", "chapter", [new ScriptLine("Hello there.", "Hello there.", true), new ScriptLine("Second line.", "Second line.", false), new ScriptLine("New paragraph.", "New paragraph.", true)]);
        var two = new ScriptChapter(2, "Middle", "chapter", [new ScriptLine("Skipped.", "Skipped.", true)]);
        var three = new ScriptChapter(3, "End", "chapter", [new ScriptLine("Bye.", "Bye.", true)]);
        var script = new NarrationScript("Talk", "Ops", "en", [one, two, three]);

        var transcript = TranscriptWriter.Write(script, [one, three], [0, 75.4], estimated: false, [two]);

        Assert.Equal("# Talk\n\nBy Ops\n\n## 00:00 · Start\n\nHello there. Second line.\n\nNew paragraph.\n\n## 01:15 · End\n\nBye.\n\n---\n\nNot in this draft: 2. Middle.\n", transcript);
    }

    [Fact]
    public void NotesRead_ReadsLabelsAndFlagsUnknownOnes()
    {
        var findings = new DeckFindings([]);
        var read = StoryboardParser.Parse("NARRATION\nAudience: New staff\nSkip: Appendix B, Legal notice\nSay it like this: Deloitte = deh-LOY-t\nEnd with: Thanks\nLanguage: en-GB\nTone: warm\n");

        var notes = NarrationNotes.Read(read.Document, findings);

        Assert.Equal(("New staff", "Thanks", "en-GB"), (notes.Audience, notes.EndWith, notes.Language));
        Assert.Equal(["Appendix B", "Legal notice"], notes.Skip);
        Assert.Equal("Deloitte", Assert.Single(notes.Pronunciations).Word);
        Assert.Equal(IssueCodes.NarrationNoteUnmatched, Assert.Single(findings.Issues).Issue.Code);
    }

    [Fact]
    public void DeckBuild_NarratedBridgesANewTopicAndSummaryKeepsTheKeyMessage()
    {
        var manifest = DoodleDeck.Manifest();

        var narrated = DeckScript.Build(manifest, manifest.Slides, NarrationMode.Narrated, null, "en-CA");
        var summary = DeckScript.Build(manifest, manifest.Slides, NarrationMode.Summary, 0.5, "en-CA");

        Assert.Equal(5, narrated.Count);
        Assert.Contains(narrated.Skip(1).SelectMany(chapter => chapter.Lines), line => line.Display.StartsWith("Next: ", StringComparison.Ordinal));
        Assert.Equal(("chart", 3), (narrated[2].Kind, narrated[2].Slide ?? 0));
        Assert.Contains(summary[3].Lines, line => line.Display == "Online orders now lead in Ontario.");
        Assert.True(summary.Sum(chapter => chapter.Lines.Count) < narrated.Sum(chapter => chapter.Lines.Count));
    }

    [Fact]
    public void SpeechPaceRate_StaysWithinTenPercent()
    {
        Assert.Equal(1, SpeechPace.Rate(100, 10, null));
        Assert.Equal(1.1, SpeechPace.Rate(100, 10, 50));
        Assert.Equal(0.9, SpeechPace.Rate(100, 10, 500));
    }
}
