using System.Text.Json;
using NeuRail.Core.Runs;
using NeuRail.Core.Widgets;

namespace NeuRail.Core.Tests.Runs;

/// <summary>Run modes, samples and quality profiles (R3.20, DEC-089).</summary>
public sealed class RunModeTests
{
    [Fact]
    public void Default_IsFinal_SoAnythingThatForgetsTheModeIsFinal()
    {
        Assert.Equal(RunMode.Final, default(RunMode));
        Assert.Equal(RunMode.Final, new RunInfo("r", "w", "x").Mode);
        Assert.Null(new RunInfo("r", "w", "x").Sample);
    }

    [Theory]
    [InlineData(RunMode.Final, "\"final\"")]
    [InlineData(RunMode.Draft, "\"draft\"")]
    [InlineData(RunMode.PlanPreview, "\"planPreview\"")]
    public void Json_Mode_IsCamelCaseText(RunMode mode, string json)
    {
        Assert.Equal(json, JsonSerializer.Serialize(mode));
        Assert.Equal(mode, JsonSerializer.Deserialize<RunMode>(json));
    }

    [Fact]
    public void Json_RunStarted_KeepsADraftsModeAndSample_AndLeavesAFinalAsBefore()
    {
        RunEvent draft = new RunStarted("run-1", "main") { Mode = RunMode.Draft, Sample = SampleOptions.Default };
        RunEvent final = new RunStarted("run-1", "main");

        var draftJson = JsonSerializer.Serialize(draft, JsonSerializerOptions.Web);
        var back = Assert.IsType<RunStarted>(JsonSerializer.Deserialize<RunEvent>(draftJson, JsonSerializerOptions.Web));

        Assert.Equal((RunMode.Draft, 20, SampleStrategy.Smart), (back.Mode, back.Sample!.Share, back.Sample.Strategy));
        Assert.DoesNotContain("mode", JsonSerializer.Serialize(final, JsonSerializerOptions.Web), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(20, SampleStrategy.Smart, null)]
    [InlineData(100, SampleStrategy.Start, null)]
    [InlineData(25, SampleStrategy.Smart, "A sample's share is one of 10, 20, 30, 50, 100 %, not 25 %.")]
    public void Problem_Share_MustBeOneOfTheSteps(int share, SampleStrategy strategy, string? problem) =>
        Assert.Equal(problem, new SampleOptions(share, strategy).Problem());

    [Fact]
    public void Problem_Selection_IsNumberedFromOneAndLimited()
    {
        Assert.NotNull(new SampleOptions(20, SampleStrategy.Selected) { Selection = [0] }.Problem());
        Assert.NotNull(new SampleOptions(20, SampleStrategy.Selected) { Selection = [.. Enumerable.Range(1, SampleOptions.MaxSelection + 1)] }.Problem());
        Assert.Null(new SampleOptions(20, SampleStrategy.Selected) { Selection = [1, 3] }.Problem());
    }

    [Theory]
    [InlineData(RunMode.Final, 3)]
    [InlineData(RunMode.Draft, 1)]
    [InlineData(RunMode.PlanPreview, 1)]
    public void QualityProfile_For_TakesTheDraftValueUnlessFinal(RunMode mode, int expected) =>
        Assert.Equal(expected, new QualityProfile<int>(1, 3).For(mode));

    [Fact]
    public void Pick_NoSampleOrFullShare_TakesEverything()
    {
        var parts = Parts("a", "b", "c");

        Assert.Equal([1, 2, 3], Sampling.Pick(parts, null));
        Assert.Equal([1, 2, 3], Sampling.Pick(parts, new SampleOptions(100, SampleStrategy.Spread)));
        Assert.Empty(Sampling.Pick([], SampleOptions.Default));
    }

    [Fact]
    public void Pick_Start_TakesTheFirstShareRoundedUp() =>
        Assert.Equal([1, 2], Sampling.Pick(Parts("a", "a", "a", "a", "a", "a"), new SampleOptions(20, SampleStrategy.Start)));

    [Fact]
    public void Pick_Spread_TakesEvenlySpacedParts() =>
        Assert.Equal([1, 6], Sampling.Pick(Parts([.. Enumerable.Repeat("a", 10)]), new SampleOptions(20, SampleStrategy.Spread)));

    [Fact]
    public void Pick_Smart_TakesTheIntroThenFlaggedThenOneOfEachKind()
    {
        var parts = new List<SampleCandidate>
        {
            new(1, "title"), new(2, "bullets"), new(3, "bullets"), new(4, "chart"), new(5, "bullets") { Flagged = true },
            new(6, "bullets"), new(7, "quote"), new(8, "bullets"), new(9, "bullets"), new(10, "bullets"),
        };

        Assert.Equal([1, 5], Sampling.Pick(parts, new SampleOptions(20, SampleStrategy.Smart)));
        // 50 % is 5 parts, but only four stand out: the intro, the flagged one and one each of chart and quote.
        Assert.Equal([1, 4, 5, 7], Sampling.Pick(parts, new SampleOptions(50, SampleStrategy.Smart)));
    }

    [Fact]
    public void Pick_SelectedAndChangedOnly_TakeWhatTheyName()
    {
        var parts = new List<SampleCandidate> { new(1, "a"), new(2, "a") { Changed = true }, new(3, "a") };

        Assert.Equal([1, 3], Sampling.Pick(parts, new SampleOptions(20, SampleStrategy.Selected) { Selection = [3, 1, 9] }));
        Assert.Equal([2], Sampling.Pick(parts, new SampleOptions(20, SampleStrategy.ChangedOnly)));
    }

    private static List<SampleCandidate> Parts(params string[] kinds) => [.. kinds.Select((kind, i) => new SampleCandidate(i + 1, kind))];
}
