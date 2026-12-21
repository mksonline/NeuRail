using NeuRail.Core.Services;

namespace NeuRail.TestKit.Media;

/// <summary>
/// A speech engine for tests (M13.2): writes silence of 0.4 s per word as a 16 kHz mono WAV, records every request, and
/// gives engine word timings when <see cref="GivesTimings"/> is set.
/// </summary>
/// <param name="name">The engine's name.</param>
/// <param name="isLocal">Whether it counts as local.</param>
public sealed class FakeSpeechEngine(string name = "fake", bool isLocal = true) : ISpeechEngine
{
    /// <summary>Seconds per word.</summary>
    public const double SecondsPerWord = 0.4;

    /// <inheritdoc />
    public string Name { get; } = name;

    /// <inheritdoc />
    public bool IsLocal { get; } = isLocal;

    /// <summary>The voices offered.</summary>
    public List<SpeechVoice> Voices { get; } =
    [
        new("f-en", "Fiona", VoiceGender.Female, "en-US", true),
        new("m-en", "Mark", VoiceGender.Male, "en-GB", true),
    ];

    /// <summary>Every request, in order.</summary>
    public List<SpeechRequest> Requests { get; } = [];

    /// <summary>Whether clips carry the engine's own word timings.</summary>
    public bool GivesTimings { get; set; }

    /// <inheritdoc />
    public Task<IReadOnlyList<SpeechVoice>> ListVoicesAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<SpeechVoice>>(Voices);

    /// <inheritdoc />
    public async Task<SpeechClip> SynthesizeAsync(SpeechRequest request, Stream wav, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(wav);
        cancellationToken.ThrowIfCancellationRequested();
        Requests.Add(request);
        var words = Math.Max(1, WordTimings.Words(request.Text).Count);
        var audio = WavAudio.Silence(TimeSpan.FromSeconds(words * SecondsPerWord / request.Rate), 16000, 1);
        await wav.WriteAsync(audio.ToWav(), cancellationToken);
        return new SpeechClip(audio.Duration, 16000, 1, WordTimings.Estimate(request.Text, audio.Duration), GivesTimings ? WordTimingSource.Engine : WordTimingSource.Estimated);
    }
}

/// <summary>Speech engines for tests: one per source kind, or none.</summary>
public sealed class FakeSpeechEngines : ISpeechEngines
{
    /// <summary>The local engine, or null for none installed.</summary>
    public ISpeechEngine? Local { get; set; } = new FakeSpeechEngine();

    /// <summary>The engine of any credential, or null.</summary>
    public ISpeechEngine? Hosted { get; set; }

    /// <summary>The sources asked for, in order.</summary>
    public List<SpeechSource> Asked { get; } = [];

    /// <inheritdoc />
    public Task<ISpeechEngine?> GetAsync(SpeechSource source, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        Asked.Add(source);
        return Task.FromResult(source.IsLocalEngine ? Local : Hosted);
    }
}
