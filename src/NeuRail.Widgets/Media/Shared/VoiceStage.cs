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
                context.RaiseTrace(TraceEntry.Create(TraceKind.Decision, "This draft uses your chosen voice source, because no local voice (Flite) is installed.", null));
            }
        }

        engine ??= engines is null ? null : await engines.GetAsync(source, cancellationToken);
        if (engine is null)
        {
            findings.Error(0, IssueCodes.NoVoiceEngine, $"{widget} has no voice: no local voice (Flite) is installed and no voice source is chosen.", "Install Flite on the server, or choose an OpenAI-compatible speech credential as the Voice source.");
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

    /// <summary>Says one beat, or reuses its kept clip.</summary>
    /// <param name="spoken">The spoken text (captions keep it).</param>
    /// <param name="pronunciations">Say it like this respellings.</param>
    /// <param name="rate">The scene's rate.</param>
    /// <param name="language">The words' language.</param>
    /// <param name="subject">The clip's artifact subject.</param>
    /// <param name="clip">The clip's name in the render plan.</param>
    /// <param name="cancellationToken">Cancels the synthesis.</param>
    /// <returns>The clip.</returns>
    /// <exception cref="WidgetException">The beat is too long, or the engine failed.</exception>
    public async Task<BeatVoice> SayAsync(string spoken, IReadOnlyList<Pronunciation> pronunciations, double rate, string language, string subject, string clip, CancellationToken cancellationToken)
    {
        var engine = Engine ?? throw new InvalidOperationException("Choose an engine first.");
        var said = Respell(spoken, pronunciations);
        if (said.Length > SpeechRequest.MaxTextLength)
        {
            throw new WidgetException($"A beat of \"{subject}\" is longer than {SpeechRequest.MaxTextLength} characters.", "Split its SAY text into BEATs.");
        }

        var key = ArtifactKey.Create(Kind, Version, new JsonObject
        {
            ["text"] = said,
            ["voice"] = Voice!.Id,
            ["engine"] = engine.Name,
            ["rate"] = rate,
            ["language"] = language,
            ["label"] = sensitivity?.ToString(), // a clip made under a lower label is never reused for a higher one
        });
        WavAudio wav;
        IReadOnlyList<WordTiming>? engineWords = null;
        if (await context.Artifacts.TryGetAsync(key, cancellationToken) is { } kept && await ReadAsync(kept, cancellationToken) is { } reused)
        {
            wav = reused;
            ClipsReused++;
        }
        else
        {
            using var output = new MemoryStream();
            var made = await engine.SynthesizeAsync(new SpeechRequest(said, Voice.Id, language) { Rate = rate }, output, cancellationToken);
            var bytes = output.ToArray();
            wav = WavAudio.Read(bytes);
            CharactersSent += said.Length;
            ClipsMade++;
            engineWords = made.Timings == WordTimingSource.Engine ? made.Words : null;
            await context.Artifacts.PutAsync(new ArtifactDraft(ArtifactFolder.Renders, subject, Kind, "audio/wav", bytes) { Key = key, Sensitivity = sensitivity }, cancellationToken);
        }

        // Engine timings count only when the text sent is the caption text; else each word gets its share of the clip.
        var words = engineWords is not null && said == spoken ? engineWords : WordTimings.Estimate(spoken, wav.Duration);
        _estimated |= engineWords is null || said != spoken;
        return new BeatVoice(new BeatAudio(wav.Duration, words, clip), wav);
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
