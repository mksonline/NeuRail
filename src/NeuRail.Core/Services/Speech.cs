using NeuRail.Core.Widgets;

namespace NeuRail.Core.Services;

/// <summary>A voice's gender, as the media widgets offer it (spec "Widget contracts").</summary>
public enum VoiceGender
{
    /// <summary>A female voice.</summary>
    Female,

    /// <summary>A male voice.</summary>
    Male,
}

/// <summary>Where a voice comes from: the server's local engine, or an OpenAI-compatible credential (M13.2 plan §12 D2).</summary>
/// <param name="Credential">The credential; empty for the local engine.</param>
public sealed record SpeechSource(CredentialRef Credential)
{
    /// <summary>The local engine (Flite, user-installed).</summary>
    public static SpeechSource Local { get; } = new(default(CredentialRef));

    /// <summary>Whether this is the local engine.</summary>
    public bool IsLocalEngine => Credential.IsEmpty;
}

/// <summary>A voice an engine offers.</summary>
/// <param name="Id">The engine's id for it, such as <c>slt</c> or <c>nova</c>.</param>
/// <param name="Name">Its name for people.</param>
/// <param name="Gender">Its gender.</param>
/// <param name="Language">The language it speaks, such as <c>en</c> or <c>en-US</c>.</param>
/// <param name="IsLocal">Whether it runs on this server.</param>
public sealed record SpeechVoice(string Id, string Name, VoiceGender Gender, string Language, bool IsLocal);

/// <summary>How to say a word (a video storyboard's "Say it like this").</summary>
/// <param name="Word">The word as written.</param>
/// <param name="SaysLike">How it sounds, such as <c>deh-LOY-t</c>.</param>
public sealed record Pronunciation(string Word, string SaysLike);

/// <summary>One piece of speech to make.</summary>
/// <param name="Text">The text to say, at most <see cref="MaxTextLength"/> characters.</param>
/// <param name="VoiceId">The voice's id from <see cref="ISpeechEngine.ListVoicesAsync"/>.</param>
/// <param name="Language">The text's language, such as <c>en-CA</c>.</param>
public sealed record SpeechRequest(string Text, string VoiceId, string Language)
{
    /// <summary>The longest text one request may carry.</summary>
    public const int MaxTextLength = 4000;

    /// <summary>The speaking rate: 1 is the voice's natural pace, 0.9 slower, 1.1 faster (0.5 to 2).</summary>
    public double Rate { get; init; } = 1;
}

/// <summary>Where the engine's word timings came from.</summary>
public enum WordTimingSource
{
    /// <summary>The engine reported them.</summary>
    Engine,

    /// <summary>Estimated from the text inside the measured clip (<see cref="WordTimings.Estimate"/>).</summary>
    Estimated,
}

/// <summary>When one word is said.</summary>
/// <param name="Start">Its start, from the clip's start.</param>
/// <param name="Length">How long it is said.</param>
/// <param name="From">Its first character in the request's text.</param>
/// <param name="To">The character after its last one.</param>
public sealed record WordTiming(TimeSpan Start, TimeSpan Length, int From, int To);

/// <summary>A piece of speech made: its WAV was written to the caller's stream.</summary>
/// <param name="Duration">How long it is.</param>
/// <param name="SampleRate">Samples per second.</param>
/// <param name="Channels">The number of channels.</param>
/// <param name="Words">When each word is said.</param>
/// <param name="Timings">Where <paramref name="Words"/> came from.</param>
public sealed record SpeechClip(TimeSpan Duration, int SampleRate, int Channels, IReadOnlyList<WordTiming> Words, WordTimingSource Timings);

/// <summary>
/// A speech engine (iteration doc §6, M13.2): text in, a 16-bit PCM WAV out, with word timings. Local engines run as
/// user-installed programs in the tool sandbox; hosted ones are reached through a credential. Widgets never start
/// processes or open connections themselves.
/// </summary>
public interface ISpeechEngine
{
    /// <summary>The engine's name, such as <c>flite</c> or the credential's name.</summary>
    string Name { get; }

    /// <summary>Whether it runs on this server, so Confidential text may go to it.</summary>
    bool IsLocal { get; }

    /// <summary>The voices it offers.</summary>
    /// <param name="cancellationToken">Cancels the listing.</param>
    /// <returns>The voices.</returns>
    Task<IReadOnlyList<SpeechVoice>> ListVoicesAsync(CancellationToken cancellationToken);

    /// <summary>Says a text, writing a 16-bit PCM WAV to <paramref name="wav"/>.</summary>
    /// <param name="request">What to say.</param>
    /// <param name="wav">Receives the WAV.</param>
    /// <param name="cancellationToken">Cancels the synthesis.</param>
    /// <returns>The clip's length and word timings.</returns>
    /// <exception cref="WidgetException">The engine failed, with what to do.</exception>
    Task<SpeechClip> SynthesizeAsync(SpeechRequest request, Stream wav, CancellationToken cancellationToken);
}

/// <summary>Finds the speech engine for a voice source.</summary>
public interface ISpeechEngines
{
    /// <summary>The engine for a source.</summary>
    /// <param name="source">The source.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>The engine, or <see langword="null"/> when none is available (no local engine installed).</returns>
    /// <exception cref="WidgetException">The credential doesn't exist or isn't an OpenAI-compatible one.</exception>
    Task<ISpeechEngine?> GetAsync(SpeechSource source, CancellationToken cancellationToken);
}
