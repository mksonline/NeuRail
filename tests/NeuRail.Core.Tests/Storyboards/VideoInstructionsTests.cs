using NeuRail.Core.Services;
using NeuRail.Core.Storyboards;
using NeuRail.Core.Validation;

namespace NeuRail.Core.Tests.Storyboards;

/// <summary>Video instructions (M13.2 plan §3 C4): a VIDEO storyboard's header and SPECIAL values as typed records.</summary>
public sealed class VideoInstructionsTests
{
    private const string Storyboard = """
        VIDEO
        Length: about 4 minutes
        Intro: A 10-second hook – "What if every order reached the ERP in seconds?"
        Outro: Thank-you card with the logo

        SLIDE 3
        SHOW: The bars grow one by one, then a big arrow points at Q3.
        SPECIAL: Slow down
        """;

    [Fact]
    public void Header_VideoStoryboard_ReadsLengthIntroAndOutro()
    {
        var issues = new List<ValidationIssue>();

        var header = VideoInstructions.Header(StoryboardParser.Parse(Storyboard).Document, issues);

        Assert.Empty(issues);
        Assert.Equal(4, header.LengthMinutes);
        Assert.StartsWith("A 10-second hook", header.Intro, StringComparison.Ordinal);
        Assert.Equal("Thank-you card with the logo", header.Outro);
    }

    [Fact]
    public void Header_LengthNotADuration_WarnsWithTheLine()
    {
        var issues = new List<ValidationIssue>();

        var header = VideoInstructions.Header(StoryboardParser.Parse("VIDEO\nLength: short\n").Document, issues);

        Assert.Null(header.LengthMinutes);
        var issue = Assert.Single(issues);
        Assert.Equal((IssueCodes.UnknownSpecial, IssueSeverity.Warning), (issue.Code, issue.Severity));
        Assert.StartsWith("Line 2:", issue.Message, StringComparison.Ordinal);
        Assert.Null(header.Intro);
    }

    [Theory]
    [InlineData("about 4 minutes", 4)]
    [InlineData("4 min", 4)]
    [InlineData("90 seconds", 1.5)]
    [InlineData("4:30", 4.5)]
    [InlineData("2.5 m", 2.5)]
    public void Minutes_Lengths_AreRead(string text, double minutes) => Assert.Equal(minutes, VideoInstructions.Minutes(text));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("soon")]
    [InlineData("3 seconds")]
    [InlineData("90 minutes")]
    public void Minutes_NotALengthOrOutOfRange_IsNull(string? text) => Assert.Null(VideoInstructions.Minutes(text));

    [Fact]
    public void Specials_EveryInstruction_IsRead()
    {
        var special = VideoInstructions.Specials(
        [
            ("Skip in video; Slow down", 4),
            ("- Pause after.\nHold 3 seconds\nNo music", 5),
            ("Say it like this: Deloitte = deh-LOY-t, \"SAP\" = S-A-P", 6),
        ]);

        Assert.True(special.Skip && special.SlowDown && special.PauseAfter && special.NoMusic);
        Assert.Equal(3, special.HoldSeconds);
        Assert.Equal([new Pronunciation("Deloitte", "deh-LOY-t"), new Pronunciation("SAP", "S-A-P")], special.Pronunciations);
        Assert.Empty(special.Unknown);
    }

    [Fact]
    public void Specials_UnknownValues_AreKeptWithTheirLine()
    {
        var special = VideoInstructions.Specials([("Zoom in; Say it like this: nothing", 9), ("Wobble", 0), ("Hold 99 s", 2)]);

        Assert.Equal(["line 9: Zoom in", "line 9: Say it like this: nothing", "Wobble"], special.Unknown);
        Assert.Equal(VideoInstructions.MaxHoldSeconds, special.HoldSeconds);
        Assert.Same(SpecialInstructions.None, SpecialInstructions.None);
    }

    [Fact]
    public void Over_TwoSources_FirstWinsAndFillsTheRest()
    {
        var storyboard = new SpecialInstructions { HoldSeconds = 2, Pronunciations = [new("SAP", "sap")], Unknown = ["a"] };
        var deck = new SpecialInstructions { Skip = true, HoldSeconds = 5, NoMusic = true, Pronunciations = [new("sap", "S-A-P"), new("ERP", "E-R-P")], Unknown = ["b"] };

        var merged = storyboard.Over(deck);

        Assert.True(merged.Skip && merged.NoMusic && !merged.SlowDown);
        Assert.Equal(2, merged.HoldSeconds);
        Assert.Equal([new Pronunciation("SAP", "sap"), new Pronunciation("ERP", "E-R-P")], merged.Pronunciations);
        Assert.Equal(["a", "b"], merged.Unknown);
        Assert.Equal(5, SpecialInstructions.None.Over(deck).HoldSeconds);
    }

    [Theory]
    [InlineData("skip", "skip")]
    [InlineData("Skip in the video", "skip")]
    [InlineData("Slower", "slow")]
    [InlineData("pause", "pause")]
    [InlineData("Mute music", "music")]
    public void Specials_Synonyms_AreRead(string text, string what)
    {
        var special = VideoInstructions.Specials([(text, 1)]);

        Assert.Equal((what == "skip", what == "slow", what == "pause", what == "music"), (special.Skip, special.SlowDown, special.PauseAfter, special.NoMusic));
        Assert.Empty(special.Unknown);
    }

    [Fact]
    public void Specials_EmptyEntriesAndHalfPairs_AreSkippedOrKept()
    {
        var special = VideoInstructions.Specials([(string.Empty, 1), ("; - ;.", 2), ("Say it like this: =x, ERP=, SAP = S-A-P", 3)]);

        Assert.Equal([new Pronunciation("SAP", "S-A-P")], special.Pronunciations);
        Assert.Equal(["line 3: Say it like this: =x, ERP=, SAP = S-A-P", "line 3: Say it like this: =x, ERP=, SAP = S-A-P"], special.Unknown);
    }

    [Fact]
    public void Over_SlowDownOrPauseOnEitherSide_IsKept()
    {
        var merged = new SpecialInstructions { SlowDown = true }.Over(new SpecialInstructions { PauseAfter = true });

        Assert.True(merged.SlowDown && merged.PauseAfter && !merged.Skip);
    }
}
