using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.TestKit;
using NeuRail.TestKit.Media;
using NeuRail.Widgets.Media.Shared;

namespace NeuRail.Widgets.Tests.Media;

/// <summary>
/// Saying a run's beats as one batch (M13.4d): kept clips reused, each new text said once, up to
/// <see cref="VoiceStage.Concurrency"/> at a time in the order asked, and the first failure stops further starts.
/// </summary>
public sealed class VoiceStageTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SayAllAsync_Beats_SaysEachNewTextOnceInOrderAtMostFourAtATime()
    {
        var engine = new SlowEngine();
        var (stage, artifacts) = await StageAsync(engine);
        string[] texts = ["One.", "Two.", "One.", "Three.", "Four.", "Five.", "Six."];

        var voices = await stage.SayAllAsync([.. texts.Select((text, index) => Beat(text, index))], Token);

        Assert.Equal(["One.", "Two.", "Three.", "Four.", "Five.", "Six."], engine.Started);
        Assert.InRange(engine.MostAtOnce, 2, VoiceStage.Concurrency);
        Assert.Equal(7, voices.Count);
        Assert.Equal(voices[0].Audio.Duration, voices[2].Audio.Duration);
        Assert.Equal(("audio/b3.wav", 6, 1), (voices[2].Audio.Clip, stage.ClipsMade, stage.ClipsReused));
        Assert.Equal(6, artifacts.Puts.Count);
    }

    [Fact]
    public async Task SayAllAsync_Rerun_ReusesTheKeptClips()
    {
        var engine = new SlowEngine();
        var (stage, artifacts) = await StageAsync(engine);
        await stage.SayAllAsync([Beat("One.", 0), Beat("Two.", 1)], Token);
        var (again, _) = await StageAsync(engine, artifacts);

        await again.SayAllAsync([Beat("One.", 0), Beat("Two, changed.", 1)], Token);

        Assert.Equal(["One.", "Two.", "Two, changed."], engine.Started);
        Assert.Equal((1, 1), (again.ClipsMade, again.ClipsReused));
    }

    [Fact]
    public async Task SayAllAsync_AFailure_StopsStartingMoreAndIsThrown()
    {
        var engine = new SlowEngine { FailOn = "Two." };
        var (stage, artifacts) = await StageAsync(engine);

        var error = await Assert.ThrowsAsync<WidgetException>(() => stage.SayAllAsync([.. Enumerable.Range(0, 20).Select(index => Beat(index == 1 ? "Two." : $"Beat {index}.", index))], Token));

        Assert.Equal("The voice failed.", error.Message);
        Assert.True(engine.Started.Count < 20, $"{engine.Started.Count} beats were started.");
        Assert.Empty(artifacts.Puts);
    }

    [Fact]
    public async Task SayAllAsync_TooLongBeat_IsRefusedBeforeAnyIsSaid()
    {
        var engine = new SlowEngine();
        var (stage, _) = await StageAsync(engine);

        await Assert.ThrowsAsync<WidgetException>(() => stage.SayAllAsync([Beat("Fine.", 0), Beat(new string('a', SpeechRequest.MaxTextLength + 1), 1)], Token));

        Assert.Empty(engine.Started);
    }

    private static BeatRequest Beat(string text, int index) => new(text, [], 1, "en-US", $"b{index + 1}", $"audio/b{index + 1}.wav");

    private static async Task<(VoiceStage Stage, MemoryArtifactStore Artifacts)> StageAsync(ISpeechEngine engine, MemoryArtifactStore? artifacts = null)
    {
        artifacts ??= new MemoryArtifactStore();
        var services = new ServiceCollection().AddSingleton<ISpeechEngines>(new FakeSpeechEngines { Local = engine }).BuildServiceProvider();
        var context = new TestWidgetContext(services, NullLogger.Instance, new RunInfo("run", "workspace", "video")) { Artifacts = artifacts };
        var stage = new VoiceStage(context, new DeckFindings([]), null);
        Assert.True(await stage.ChooseAsync(SpeechSource.Local, VoiceGender.Female, "en-US", draft: false, Token));
        return (stage, artifacts);
    }

    // Takes a moment per beat, so beats overlap, and records the order they start in and the most at once.
    private sealed class SlowEngine : ISpeechEngine
    {
        private readonly Lock _lock = new();
        private int _running;

        public List<string> Started { get; } = [];

        public int MostAtOnce { get; private set; }

        public string? FailOn { get; init; }

        public string Name => "slow";

        public bool IsLocal => true;

        public Task<IReadOnlyList<SpeechVoice>> ListVoicesAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<SpeechVoice>>([new SpeechVoice("f", "F", VoiceGender.Female, "en-US", true)]);

        public async Task<SpeechClip> SynthesizeAsync(SpeechRequest request, Stream wav, CancellationToken cancellationToken)
        {
            lock (_lock)
            {
                Started.Add(request.Text);
                MostAtOnce = Math.Max(MostAtOnce, ++_running);
            }

            try
            {
                await Task.Delay(40, cancellationToken);
                if (request.Text == FailOn)
                {
                    throw new WidgetException("The voice failed.", "Try again.");
                }

                var audio = WavAudio.Silence(TimeSpan.FromSeconds(request.Text.Length / 10.0), 16000, 1);
                await wav.WriteAsync(audio.ToWav(), cancellationToken);
                return new SpeechClip(audio.Duration, 16000, 1, WordTimings.Estimate(request.Text, audio.Duration), WordTimingSource.Estimated);
            }
            finally
            {
                lock (_lock)
                {
                    _running--;
                }
            }
        }
    }
}
