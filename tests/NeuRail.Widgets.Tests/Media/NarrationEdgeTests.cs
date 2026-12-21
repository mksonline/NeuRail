using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.TestKit.Media;
using NeuRail.Widgets.Media.Narration;

namespace NeuRail.Widgets.Tests.Media;

/// <summary>Audio Narration's helpers at their edges (M13.3): frame headers, tags and trailers, tables, speech rules and clean-up.</summary>
public sealed class NarrationEdgeTests
{
    private const string LongLine = "The field teams finished every planned visit this quarter and reported fewer repeat calls.";

    [Theory]
    [InlineData(new byte[] { 0xFF, 0xFB, 0x90 })] // too short
    [InlineData(new byte[] { 0x00, 0xFB, 0x90, 0xC0 })] // no sync
    [InlineData(new byte[] { 0xFF, 0xEB, 0x90, 0xC0 })] // reserved version
    [InlineData(new byte[] { 0xFF, 0xFD, 0x90, 0xC0 })] // Layer II
    [InlineData(new byte[] { 0xFF, 0xFB, 0x00, 0xC0 })] // free bit rate
    [InlineData(new byte[] { 0xFF, 0xFB, 0xF0, 0xC0 })] // bad bit rate
    [InlineData(new byte[] { 0xFF, 0xFB, 0x9C, 0xC0 })] // reserved sample rate
    public void Mp3Header_NotALayerIIIFrame_IsNull(byte[] bytes) => Assert.Null(Mp3File.Header(bytes));

    [Fact]
    public void Mp3Header_ReadsMpeg25StereoWithCrcAndPadding()
    {
        var header = Mp3File.Header([0xFF, 0xE2, 0x42, 0x00]);

        Assert.Equal(new Mp3File.FrameHeader(209, 11025, 576, 2, false, true), header);
    }

    [Fact]
    public void Mp3Read_TagWithFooterApeTrailer_ReadsTheFrames()
    {
        var frames = FakeAudioEncoder.Silence(Mp3Format.Draft, TimeSpan.FromSeconds(1));
        byte[] tag = [.. "ID3"u8, 4, 0, 0x10, 0, 0, 0, 5, .. new byte[5], .. "3DI"u8, 4, 0, 0x10, 0, 0, 0, 5];
        byte[] file = [.. tag, .. frames, .. "APETAGEX"u8, .. new byte[24]];

        var audio = Mp3File.Read(file);

        Assert.Equal((22050, 576, 1), (audio.SampleRate, audio.SamplesPerFrame, audio.Channels));
        Assert.Equal(frames.Length, audio.Frames.Length);
    }

    [Fact]
    public void Mp3Read_ZeroPaddingAndAFrameCutShort_AreLeftOut()
    {
        var frames = FakeAudioEncoder.Silence(Mp3Format.Final, TimeSpan.FromMilliseconds(200));
        var count = Mp3File.Read(frames).FrameCount;

        Assert.Equal(count, Mp3File.Read((byte[])[.. frames, .. new byte[100]]).FrameCount);
        Assert.Equal(count, Mp3File.Read((byte[])[.. frames, .. frames.AsSpan(0, 40)]).FrameCount);
    }

    [Fact]
    public void Mp3Read_BrokenTag_Throws()
    {
        byte[] file = [.. "ID3"u8, 3, 0, 0, 0x7F, 0x7F, 0x7F, 0x7F, .. FakeAudioEncoder.Silence(Mp3Format.Final, TimeSpan.FromMilliseconds(30))];

        Assert.Contains("broken ID3 tag", Assert.Throws<WidgetException>(() => Mp3File.Read(file)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Mp3Read_FormatChangesPartWay_Throws()
    {
        byte[] file = [.. FakeAudioEncoder.Silence(Mp3Format.Final, TimeSpan.FromMilliseconds(100)), .. FakeAudioEncoder.Silence(Mp3Format.Draft, TimeSpan.FromMilliseconds(100))];

        Assert.Contains("changes its sample rate", Assert.Throws<WidgetException>(() => Mp3File.Read(file)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Mp3Read_SomethingAfterTheFrames_Throws()
    {
        byte[] file = [.. FakeAudioEncoder.Silence(Mp3Format.Final, TimeSpan.FromMilliseconds(100)), .. "not audio at all"u8];

        Assert.Contains("isn't an MPEG audio frame", Assert.Throws<WidgetException>(() => Mp3File.Read(file)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Mp3Read_NothingButATag_Throws()
    {
        var tag = Id3Writer.Write("Only a tag", null, []);

        Assert.Contains("no audio frames", Assert.Throws<WidgetException>(() => Mp3File.Read(tag)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Mp3Read_VbriAndMpeg2XingFrames_HoldNoAudio()
    {
        var final = FakeAudioEncoder.Silence(Mp3Format.Final, TimeSpan.FromMilliseconds(100));
        var vbri = FakeAudioEncoder.Silence(Mp3Format.Final, TimeSpan.FromMilliseconds(1));
        "VBRI"u8.CopyTo(vbri.AsSpan(36));
        var draft = FakeAudioEncoder.Silence(Mp3Format.Draft, TimeSpan.FromMilliseconds(100));
        var xing = FakeAudioEncoder.Silence(Mp3Format.Draft, TimeSpan.FromMilliseconds(1));
        "Xing"u8.CopyTo(xing.AsSpan(4 + 9));

        Assert.Equal(Mp3File.Read(final).FrameCount, Mp3File.Read((byte[])[.. vbri, .. final]).FrameCount);
        Assert.Equal(Mp3File.Read(draft).FrameCount, Mp3File.Read((byte[])[.. xing, .. draft]).FrameCount);
    }

    [Fact]
    public void Mp3Read_OnlyAnInfoFrame_HasNoFramesAndNoLength()
    {
        var info = FakeAudioEncoder.Silence(Mp3Format.Final, TimeSpan.FromMilliseconds(1));
        "Info"u8.CopyTo(info.AsSpan(4 + 17));

        var audio = Mp3File.Read(info);

        Assert.Equal((0, 0), (audio.FrameCount, audio.Frames.Length));
        Assert.Equal(TimeSpan.Zero, new Mp3Audio(ReadOnlyMemory<byte>.Empty, 3, 0, 1152, 1).Duration);
    }

    [Fact]
    public void Mp3Join_NoParts_Throws() =>
        Assert.Contains("no chapters", Assert.Throws<WidgetException>(() => Mp3File.Join([])).Message, StringComparison.Ordinal);

    [Fact]
    public void TableDescribe_HeaderOnly_HasNoRows() =>
        Assert.Equal(["The table has no rows."], TableSpeech.Describe([["Region", "Visits"]], null));

    [Fact]
    public void TableDescribe_OneValueRow_GivesItsValue() =>
        Assert.Equal(["Table 3 gives Visits for North: 40."], TableSpeech.Describe([["Region", "Visits"], ["North", "40"]], "Table 3."));

    [Fact]
    public void TableDescribe_MonthsFalling_SaysItFalls()
    {
        var sentences = TableSpeech.Describe([["Month", "Backlog"], ["Jan", "90"], ["Feb", "70"], ["Mar", "50"]], "Backlog by month");

        Assert.Equal("The table \"Backlog by month\" compares Backlog by Month: Jan is highest at 90, and Mar lowest at 50.", sentences[0]);
        Assert.Equal("Backlog falls from 90 in Jan to 50 in Mar.", sentences[1]);
    }

    [Fact]
    public void TableDescribe_YearsFlat_SaysItEndsWhereItStarted()
    {
        var sentences = TableSpeech.Describe([["Year", ""], ["2022", "5%"], ["2023", "7%"], ["2024", "5%"]], null);

        Assert.Equal("The values ends where it started, at 5% in 2024.", sentences[1]);
    }

    [Fact]
    public void TableDescribe_OnlyNumbers_NamesRowsByPosition()
    {
        var sentences = TableSpeech.Describe([["Cost", "Units"], ["$1.5M", "10"], ["$2bn", "12"], ["-3K", "9"]], null);

        Assert.Equal(["The table compares Cost by row: row 2 is highest at $2bn, and row 3 lowest at -3K."], sentences);
    }

    [Fact]
    public void TableDescribe_TextWithoutHeaderNames_CountsOneRow() =>
        Assert.Equal(["The table lists 1 row."], TableSpeech.Describe([["", ""], ["North", "Open"]], null));

    [Theory]
    [InlineData("12%", 12)]
    [InlineData("−3K", -3000)]
    [InlineData("€ 2.5 bn", 2_500_000_000)]
    [InlineData("1,250", 1250)]
    public void TableNumber_ReadsSignsCurrencyAndScale(string cell, double expected) => Assert.Equal((decimal)expected, TableSpeech.Number(cell));

    [Fact]
    public void TableNumber_Words_IsNull() => Assert.Null(TableSpeech.Number("about ten"));

    [Fact]
    public void Sentences_KeepsInitialsTogetherAndKeepsATailWithoutAFullStop()
    {
        var sentences = NarrationSpeech.Sentences("J. Smith led the work. It ended well");

        Assert.Equal(["J. Smith led the work.", "It ended well"], sentences);
    }

    [Fact]
    public void Spoken_LanguageWithoutRulesOrMostlyCapitals_IsLeftAlone()
    {
        Assert.Equal("Die AWS Kosten", NarrationSpeech.Spoken("Die AWS Kosten", "de"));
        Assert.Equal("THE AWS PLAN", NarrationSpeech.Spoken("THE AWS PLAN", "en"));
        Assert.Equal("The APIs and the C D Ns", NarrationSpeech.Spoken("The APIs and the CDNs", "en"));
    }

    [Fact]
    public void Narrated_LongParenthesesBecomeTheirOwnSentence()
    {
        var lines = NarrationSpeech.Narrated("The plan worked (although the north region needed two more weeks to finish its visits).");

        Assert.Equal(["The plan worked.", "Although the north region needed two more weeks to finish its visits."], lines);
    }

    [Fact]
    public void Lines_CutsVeryLongSentencesAndJoinsShortOnes()
    {
        var lines = NarrationSpeech.Lines([new string('a', 1200) + ".", "Short one.", "Short two."]);

        Assert.Equal(NarrationSpeech.MaxLine, lines[0].Length);
        Assert.Contains(lines, line => line.Contains("Short one. Short two.", StringComparison.Ordinal));
    }

    [Fact]
    public void Sentence_EndsWithAFullStop()
    {
        Assert.Equal(string.Empty, NarrationSpeech.Sentence("   "));
        Assert.Equal("Costs fell.", NarrationSpeech.Sentence("Costs fell:"));
        Assert.Equal("Costs fell?", NarrationSpeech.Sentence("Costs fell?"));
        Assert.Equal(string.Empty, NarrationSpeech.Capitalize(string.Empty));
    }

    [Fact]
    public void Clean_PlainText_FindsCapitalHeadingsAndLeavesOutTheContents()
    {
        var text = string.Join("\n", "CONTENTS", "Introduction ........ 1", "Results . . . . 4", string.Empty, "INTRODUCTION", string.Empty, LongLine, string.Empty, "Field Results", string.Empty, LongLine + " Costs stayed close to the plan-", "ned budget all quarter.", string.Empty, "Page 2 of 9");

        var cleaned = DocumentCleaner.Clean(text, "report.txt");

        Assert.Equal(["INTRODUCTION", "Field Results"], cleaned.Chapters.Select(chapter => chapter.Title));
        Assert.True(cleaned.Counts.Contents >= 2);
        Assert.Contains("planned budget", cleaned.Chapters[1].Blocks[0].Text, StringComparison.Ordinal);
        Assert.Equal(1, cleaned.Counts.PageNumbers);
    }

    [Fact]
    public void Clean_Markdown_ReadsTablesFiguresFormulasListsAndRepeats()
    {
        const string text = """
            # Report

            ## Contents

            - Costs
            - Visits

            ## Costs

            Table 2: Costs by region
            | Region | Cost |
            | --- | --- |
            | North | 10 |
            | South | 20 |

            Figure 1: Visits by region over the year

            $$
            E = mc^2
            $$

            - First point
            - Second point

            The same paragraph appears three times in this report.

            The same paragraph appears three times in this report.

            The same paragraph appears three times in this report.

            ~~~
            plain code
            ~~~

            ## Costs again ##

            Last words.
            """;

        var cleaned = DocumentCleaner.Clean(text, "report.md");
        var described = 0;
        var units = DocumentScript.Units(cleaned.Chapters[0], ref described);
        var spoken = string.Join(" ", units.SelectMany(unit => unit.Sentences));

        Assert.Equal(["Costs", "Costs again"], cleaned.Chapters.Select(chapter => chapter.Title));
        Assert.Contains(cleaned.Chapters[0].Blocks, block => block.Kind == BlockKind.Table && block.Text.StartsWith("Table 2", StringComparison.Ordinal));
        Assert.Contains("Table 2, Costs by region, compares Cost by Region", spoken, StringComparison.Ordinal);
        Assert.Contains("Figure 1 shows visits by region over the year.", spoken, StringComparison.Ordinal);
        Assert.Contains("First point", spoken, StringComparison.Ordinal);
        Assert.Equal(1, units.Count(unit => unit.Sentences.Contains("The same paragraph appears three times in this report.")));
        Assert.True(described >= 3);
        Assert.Equal(2, cleaned.Counts.Repeats);
        Assert.True(cleaned.Counts.Contents >= 2);
    }

    [Fact]
    public void Clean_ScannedPagesAndNoHeadings_IsOneChapter()
    {
        var text = string.Join("\n", "[Page 1]", LongLine, "[Page 2 has no text layer: it needs OCR]", "[Page 3]", LongLine + " More.");

        var cleaned = DocumentCleaner.Clean(text, "scan.pdf");

        Assert.Equal("Scan", cleaned.Title);
        Assert.Single(cleaned.Chapters);
        Assert.True(cleaned.HasPages);
    }

    [Fact]
    public void Clean_Empty_HasNoChapters()
    {
        var cleaned = DocumentCleaner.Clean(string.Empty, "empty.txt");

        Assert.Empty(cleaned.Chapters);
    }

    [Fact]
    public void Clean_PptxWithoutTitles_NamesSlidesFromTheirText()
    {
        const string text = """
            ## Slide 1
            [TextBox "TextBox 2"]
            Our three goals
            - Faster visits

            ## Slide 2
            [Picture "Chart" 1,1 2x2: Visits by region this year]
            [Picture "Logo" 1,1 2x2: Logo]
            """;

        var cleaned = DocumentCleaner.Clean(text, "deck.pptx");

        Assert.Equal("Our three goals", cleaned.Chapters[0].Title);
        Assert.Equal(2, cleaned.Chapters.Count);
        Assert.Equal(1, cleaned.Counts.Decorative);
    }
}
