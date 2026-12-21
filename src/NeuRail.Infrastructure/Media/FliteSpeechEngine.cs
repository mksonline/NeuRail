using System.Globalization;
using System.Text;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Readiness;
using NeuRail.Infrastructure.Tools;

namespace NeuRail.Infrastructure.Media;

/// <summary>
/// The local voice (M13.2 plan §5 "Voice choice", §13): CMU Flite, installed by the administrator, with its built-in
/// English voices <c>slt</c> (female) and <c>rms</c> (male). The text goes into a file in the work folder, never an
/// argument; the rate becomes Flite's duration stretch. Flite gives no word timings, so they are estimated (D3).
/// </summary>
/// <param name="programs">Starts Flite.</param>
public sealed class FliteSpeechEngine(MediaPrograms programs) : ISpeechEngine
{
    /// <summary>The engine's name.</summary>
    public const string EngineName = "flite";

    /// <summary>The longest synthesis, before Flite is stopped.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

    private const string TextFile = "say.txt";
    private const string WavFile = "say.wav";

    /// <summary>Flite's voices.</summary>
    public static IReadOnlyList<SpeechVoice> Voices { get; } =
    [
        new("slt", "Flite slt", VoiceGender.Female, "en-US", IsLocal: true),
        new("rms", "Flite rms", VoiceGender.Male, "en-US", IsLocal: true),
    ];

    /// <inheritdoc />
    public string Name => EngineName;

    /// <inheritdoc />
    public bool IsLocal => true;

    /// <inheritdoc />
    public Task<IReadOnlyList<SpeechVoice>> ListVoicesAsync(CancellationToken cancellationToken) => Task.FromResult(Voices);

    /// <inheritdoc />
    public async Task<SpeechClip> SynthesizeAsync(SpeechRequest request, Stream wav, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(wav);
        var result = await programs.RunAsync(EnvironmentDetector.Flite, "Flite", Start(request), cancellationToken).ConfigureAwait(false);
        if (!result.Files.TryGetValue(WavFile, out var bytes))
        {
            throw new WidgetException("Flite wrote no audio.", "Check that Flite works on the server (Environment page).");
        }

        var audio = WavAudio.Read(bytes);
        await wav.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
        return new SpeechClip(audio.Duration, audio.SampleRate, audio.Channels, WordTimings.Estimate(request.Text, audio.Duration), WordTimingSource.Estimated);
    }

    /// <summary>What Flite is started with: only NeuRail's arguments, the text in a file.</summary>
    /// <param name="request">What to say.</param>
    /// <returns>The start.</returns>
    /// <exception cref="WidgetException">The text is too long, or the voice isn't one of Flite's.</exception>
    internal static ProgramStart Start(SpeechRequest request)
    {
        if (request.Text.Length > SpeechRequest.MaxTextLength)
        {
            throw new WidgetException($"The text to say is longer than {SpeechRequest.MaxTextLength} characters.", "Split it into shorter beats.");
        }

        var voice = Voices.FirstOrDefault(item => item.Id == request.VoiceId)
            ?? throw new WidgetException($"Flite has no voice \"{request.VoiceId}\".", "Choose Female or Male.");
        var stretch = 1 / Math.Clamp(request.Rate, 0.5, 2);
        return new ProgramStart(
            "flite",
            ["-f", TextFile, "-voice", voice.Id, "--setf", string.Create(CultureInfo.InvariantCulture, $"duration_stretch={stretch:0.###}"), "-o", WavFile],
            Timeout,
            IsolationCommand: null,
            WorkRoot: null)
        {
            InputFiles = new Dictionary<string, ReadOnlyMemory<byte>> { [TextFile] = Encoding.UTF8.GetBytes(request.Text) },
            OutputFiles = [WavFile],
            MaxOutputFileBytes = WavAudio.MaxBytes,
        };
    }
}
