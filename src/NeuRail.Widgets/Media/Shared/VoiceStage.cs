using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using NeuRail.Core.Artifacts;
using NeuRail.Core.Data;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.Widgets.Shared;

namespace NeuRail.Widgets.Media.Shared;

/// <summary>A beat's voice, measured or estimated: its length, word timings and clip name.</summary>
/// <param name="Duration">How long it is said.</param>
/// <param name="Words">When each word is said.</param>
/// <param name="Clip">The clip's name in a render plan, or null when estimated.</param>
internal sealed record BeatAudio(TimeSpan Duration, IReadOnlyList<WordTiming> Words, string? Clip);

/// <summary>A beat's voice clip as made or reused: its WAV and timings.</summary>
/// <param name="Audio">The timings and clip name.</param>
/// <param name="Wav">The clip's samples.</param>
internal sealed record BeatVoice(BeatAudio Audio, WavAudio Wav);

/// <summary>One beat to say.</summary>
/// <param name="Spoken">The spoken text (captions keep it).</param>
/// <param name="Pronunciations">Say it like this respellings.</param>
/// <param name="Rate">The rate.</param>
/// <param name="Language">The words' language.</param>
/// <param name="Subject">The clip's artifact subject.</param>
/// <param name="Clip">The clip's name in the render plan.</param>
internal sealed record BeatRequest(string Spoken, IReadOnlyList<Pronunciation> Pronunciations, double Rate, string Language, string Subject, string Clip);

/// <summary>
/// The media widgets' voice stage (M13.2 plan §5 "Voice choice", "Spoken text", §12 D2, D3, D11, D12; shared with Audio
/// Narration in M13.3): picks the engine and voice, refuses a hosted voice for Confidential words before any call
/// (FCH8311), says each beat (Say it like this respells words in the text sent to the voice only) and keeps each clip as
/// an artifact keyed by its text, voice, engine, rate and language, so a rerun says only the beats that changed.
/// </summary>
/// <param name="context">The widget's context.</param>
/// <param name="findings">Receives the issues.</param>
/// <param name="sensitivity">The words' label; Confidential keeps them on a local voice.</param>
/// <param name="widget">The widget's name in messages, such as Doodle Video.</param>
/// <param name="source">What the words come from in messages, such as deck or document.</param>
internal sealed partial class VoiceStage(IWidgetContext context, DeckFindings findings, Sensitivity? sensitivity, string widget = "Doodle Video", string source = "deck")
{
    /// <summary>The version of the voice clips: raise it when the same inputs give different clips.</summary>
    public const int Version = 1;

    /// <summary>The artifact kind of a voice clip.</summary>
    public const string Kind = "voice";

    /// <summary>
    /// How many beats are said at once (M13.4d): a local voice starts a program per beat, and Windows' speech engine alone
    /// takes seconds to start, so beats overlap; requests still start in order.
    /// </summary>
    public const int Concurrency = 4;

    private bool _estimated;

    /// <summary>The engine chosen, once <see cref="ChooseAsync"/> found one.</summary>
    public ISpeechEngine? Engine { get; private set; }

    /// <summary>The voice chosen.</summary>
    public SpeechVoice? Voice { get; private set; }

    /// <summary>Whether any clip's word timings were estimated.</summary>
    public bool Estimated => _estimated;

    /// <summary>Characters sent to the voice in this run (reused clips cost none).</summary>
    public int CharactersSent { get; private set; }

    /// <summary>Beats said by the voice in this run.</summary>
    public int ClipsMade { get; private set; }

    /// <summary>Beats whose kept clip was reused.</summary>
    public int ClipsReused { get; private set; }

    private bool Confidential => sensitivity >= Sensitivity.Confidential;

    /// <summary>
    /// Chooses the engine and voice. Drafts use the local engine when there is one (DEC-089 draft profile), else the chosen
    /// source with an Info (D11). No engine: FCH8315; a Confidential deck with a hosted engine: FCH8311.
    /// </summary>
    /// <param name="source">The Voice source property.</param>
    /// <param name="gender">The Voice property.</param>
    /// <param name="language">The words' language.</param>
    /// <param name="draft">Whether this is a draft.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>True when an engine and voice were chosen; false when an error was found.</returns>
    public async Task<bool> ChooseAsync(SpeechSource source, VoiceGender gender, string language, bool draft, CancellationToken cancellationToken)
    {
        var engines = context.Services.GetService(typeof(ISpeechEngines)) as ISpeechEngines;
        ISpeechEngine? engine = null;
        if (engines is not null && draft && !source.IsLocalEngine)
        {
            engine = await engines.GetAsync(SpeechSource.Local, cancellationToken);
            if (engine is null)
            {
                context.RaiseTrace(TraceEntry.Create(TraceKind.Decision, "This draft uses your chosen voice source, because no local voice is installed.", null));
            }
        }

        engine ??= engines is null ? null : await engines.GetAsync(source, cancellationToken);
        if (engine is null)
        {
            findings.Error(0, IssueCodes.NoVoiceEngine, $"{widget} has no voice: no local voice is installed and no voice source is chosen.", "Add a system voice (Windows, macOS) or install Flite (Linux) on the server, or choose an OpenAI-compatible speech credential as the Voice source.");
            return false;
        }

        if (Confidential && !engine.IsLocal)
        {
            findings.Error(0, IssueCodes.HostedVoiceConfidential, $"The {source} is {sensitivity}, so its words can't go to the hosted voice \"{engine.Name}\".", "Choose Local as the Voice source, or a speech server at a local address.");
            return false;
        }

        Engine = engine;
        Voice = Pick(await engine.ListVoicesAsync(cancellationToken), gender, language);
        return Voice is not null;
    }

    /// <summary>
    /// Says beats, or reuses their kept clips: kept clips are looked up and new ones kept one at a time, while the voice
    /// says up to <see cref="Concurrency"/> new beats at once (each text once), started in order.
    /// </summary>
    /// <param name="beats">The beats.</param>
    /// <param name="cancellationToken">Cancels the synthesis.</param>
    /// <returns>Each beat's clip, in order.</returns>
    /// <exception cref="WidgetException">A beat is too long, or the engine failed.</exception>
    public async Task<IReadOnlyList<BeatVoice>> SayAllAsync(IReadOnlyList<BeatRequest> beats, CancellationToken cancellationToken)
    {
        var engine = Engine ?? throw new InvalidOperationException("Choose an engine first.");
        var said = new string[beats.Count];
        var keys = new ArtifactKey[beats.Count];
        var reused = new WavAudio?[beats.Count];
        for (var index = 0; index < beats.Count; index++)
        {
            var beat = beats[index];
            said[index] = Respell(beat.Spoken, beat.Pronunciations);
            if (said[index].Length > SpeechRequest.MaxTextLength)
            {
                throw new WidgetException($"A beat of \"{beat.Subject}\" is longer than {SpeechRequest.MaxTextLength} characters.", "Split its SAY text into BEATs.");
            }

            keys[index] = ArtifactKey.Create(Kind, Version, new JsonObject
            {
                ["text"] = said[index],
                ["voice"] = Voice!.Id,
                ["engine"] = engine.Name,
                ["rate"] = beat.Rate,
                ["language"] = beat.Language,
                ["label"] = sensitivity?.ToString(), // a clip made under a lower label is never reused for a higher one
            });
            if (await context.Artifacts.TryGetAsync(keys[index], cancellationToken) is { } artifact)
            {
                reused[index] = await ReadAsync(artifact, cancellationToken);
            }
        }

        // Each new text is said once, even when beats repeat it.
        var first = new Dictionary<ArtifactKey, int>();
        for (var index = 0; index < beats.Count; index++)
        {
            if (reused[index] is null)
            {
                first.TryAdd(keys[index], index);
            }
        }

        var made = await SynthesizeAsync(engine, [.. first.Values.Select(index => new SpeechRequest(said[index], Voice!.Id, beats[index].Language) { Rate = beats[index].Rate })], cancellationToken);
        var clips = first.Keys.Zip(made).ToDictionary(pair => pair.First, pair => pair.Second);
        var voices = new List<BeatVoice>(beats.Count);
        var kept = new HashSet<ArtifactKey>();
        for (var index = 0; index < beats.Count; index++)
        {
            var beat = beats[index];
            WavAudio wav;
            IReadOnlyList<WordTiming>? engineWords = null;
            if (reused[index] is { } clip)
            {
                wav = clip;
                ClipsReused++;
            }
            else
            {
                var (bytes, spoken) = clips[keys[index]];
                wav = WavAudio.Read(bytes);
                engineWords = spoken.Timings == WordTimingSource.Engine ? spoken.Words : null;
                if (kept.Add(keys[index]))
                {
                    CharactersSent += said[index].Length;
                    ClipsMade++;
                    await context.Artifacts.PutAsync(new ArtifactDraft(ArtifactFolder.Renders, beat.Subject, Kind, "audio/wav", bytes) { Key = keys[index], Sensitivity = sensitivity }, cancellationToken);
                }
                else
                {
                    ClipsReused++;
                }
            }

            // Engine timings count only when the text sent is the caption text; else each word gets its share of the clip.
            var words = engineWords is not null && said[index] == beat.Spoken ? engineWords : WordTimings.Estimate(beat.Spoken, wav.Duration);
            _estimated |= engineWords is null || said[index] != beat.Spoken;
            voices.Add(new BeatVoice(new BeatAudio(wav.Duration, words, beat.Clip), wav));
        }

        return voices;
    }

    // Starts each request in order, at most Concurrency at a time; the first failure stops starting more and is thrown.
    private static async Task<(byte[] Bytes, SpeechClip Clip)[]> SynthesizeAsync(ISpeechEngine engine, IReadOnlyList<SpeechRequest> requests, CancellationToken cancellationToken)
    {
        using var gate = new SemaphoreSlim(Concurrency);
        using var failed = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var tasks = new List<Task<(byte[], SpeechClip)>>(requests.Count);
        async Task<(byte[], SpeechClip)> SayAsync(SpeechRequest request)
        {
            try
            {
                using var output = new MemoryStream();
                var clip = await engine.SynthesizeAsync(request, output, failed.Token);
                return (output.ToArray(), clip);
            }
            catch
            {
                await failed.CancelAsync();
                throw;
            }
            finally
            {
                gate.Release();
            }
        }

        try
        {
            foreach (var request in requests)
            {
                await gate.WaitAsync(failed.Token);
                tasks.Add(SayAsync(request));
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // A request failed: its exception is thrown below.
        }

        return await Task.WhenAll(tasks);
    }

    /// <summary>Replaces each Say it like this word, as a whole word, by its respelling.</summary>
    /// <param name="text">The spoken text.</param>
    /// <param name="pronunciations">The respellings.</param>
    /// <returns>The text sent to the voice.</returns>
    public static string Respell(string text, IReadOnlyList<Pronunciation> pronunciations)
    {
        foreach (var pronunciation in pronunciations.Where(entry => entry.Word.Length > 0))
        {
            text = Regex.Replace(text, $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(pronunciation.Word)}(?![\p{{L}}\p{{N}}])", pronunciation.SaysLike.Replace("$", "$$", StringComparison.Ordinal), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        }

        return text;
    }

    // The voice of the gender in the deck's language; else another gender in the language; else the gender in any
    // language (FCH8304, an error for a Confidential deck, which gets no hosted fallback).
    private SpeechVoice? Pick(IReadOnlyList<SpeechVoice> voices, VoiceGender gender, string language)
    {
        var primary = language.Split('-')[0];
        bool Speaks(SpeechVoice voice) => voice.Language == "*" || voice.Language.Split('-')[0].Equals(primary, StringComparison.OrdinalIgnoreCase);
        if (voices.FirstOrDefault(voice => Speaks(voice) && voice.Gender == gender) is { } exact)
        {
            return exact;
        }

        if (voices.FirstOrDefault(Speaks) is { } other)
        {
            findings.Warning(0, IssueCodes.VoiceUnsuited, $"\"{Engine!.Name}\" has no {gender.ToString().ToLowerInvariant()} voice for {language}, so {other.Name} speaks.", "Choose the other voice, or another voice source.");
            return other;
        }

        var fallback = voices.FirstOrDefault(voice => voice.Gender == gender) ?? voices.FirstOrDefault();
        var message = $"\"{Engine!.Name}\" can't speak {language}{(fallback is null ? "." : $", so {fallback.Name} reads the text.")}";
        if (Confidential || fallback is null)
        {
            findings.Error(0, IssueCodes.VoiceUnsuited, message, $"Choose a voice source that speaks the {source}'s language and runs locally.");
            return null;
        }

        findings.Warning(0, IssueCodes.VoiceUnsuited, message, $"Choose a voice source that speaks the {source}'s language.");
        return fallback;
    }

    private async Task<WavAudio?> ReadAsync(ArtifactRef kept, CancellationToken cancellationToken)
    {
        try
        {
            return await BoundedRead.ReadKeptAsync(context.Artifacts, kept, WavAudio.MaxBytes, cancellationToken) is { } bytes ? WavAudio.Read(bytes) : null;
        }
        catch (Exception exception) when (exception is WidgetException or InvalidDataException)
        {
            return null;
        }
    }
}
