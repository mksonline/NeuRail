using System.Text.Json.Nodes;
using NeuRail.Core.Artifacts;
using NeuRail.Core.Data;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Widgets.Media.Shared;
using NeuRail.Widgets.Shared;

namespace NeuRail.Widgets.Media.Narration;

/// <summary>
/// Narration's render stage per chapter (M13.3 plan §4 "Audio", R3.25): each line said by the voice (kept and reused by
/// <see cref="VoiceStage"/>), the chapter's clips joined with pauses into one WAV, and that WAV encoded once as a
/// constant-bit-rate MP3 kept as a Renders artifact keyed by its audio and format, so a changed paragraph re-encodes one
/// chapter and the others are reused.
/// </summary>
internal sealed class ChapterAudio(IWidgetContext context, IAudioEncoder encoder, VoiceStage voices, Sensitivity? sensitivity)
{
    /// <summary>The version of the chapter MP3s: raise it when the same audio gives different files.</summary>
    public const int Version = 1;

    /// <summary>The artifact kind of a chapter MP3.</summary>
    public const string Kind = "chapter";

    /// <summary>Seconds of silence before the first chapter.</summary>
    public const double FirstPause = 0.3;

    /// <summary>Seconds of silence before every other chapter (spec: "a short pause before it").</summary>
    public const double ChapterPause = 1.2;

    /// <summary>Seconds between paragraphs.</summary>
    public const double ParagraphPause = 0.6;

    /// <summary>Seconds between lines of one paragraph.</summary>
    public const double LinePause = 0.25;

    /// <summary>Seconds of silence after each chapter's last line.</summary>
    public const double Tail = 0.3;

    /// <summary>Chapters encoded in this run.</summary>
    public int Encoded { get; private set; }

    /// <summary>Chapters whose kept MP3 was reused.</summary>
    public int Reused { get; private set; }

    /// <summary>The silence before a line.</summary>
    /// <param name="index">The line's index in its chapter.</param>
    /// <param name="line">The line.</param>
    /// <param name="firstChapter">Whether its chapter is the first one heard.</param>
    /// <returns>The pause in seconds.</returns>
    public static double PauseBefore(int index, ScriptLine line, bool firstChapter) =>
        index == 0 ? (firstChapter ? FirstPause : ChapterPause) : line.StartsParagraph ? ParagraphPause : LinePause;

    /// <summary>
    /// The chapters' MP3s: every chapter's lines said as one batch (so a local voice overlaps them), then each chapter's
    /// clips joined with pauses and encoded, or its kept file reused.
    /// </summary>
    /// <param name="chapters">The chapters, in the order heard.</param>
    /// <param name="pronunciations">Say it like this respellings.</param>
    /// <param name="rate">The speaking rate.</param>
    /// <param name="language">The language.</param>
    /// <param name="format">The MP3 format.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>Each chapter's MP3 bytes, in order.</returns>
    public async Task<IReadOnlyList<byte[]>> ChaptersAsync(IReadOnlyList<ScriptChapter> chapters, IReadOnlyList<Pronunciation> pronunciations, double rate, string language, Mp3Format format, CancellationToken cancellationToken)
    {
        var said = await voices.SayAllAsync(
            [.. chapters.SelectMany(chapter => chapter.Lines.Select((line, index) => new BeatRequest(line.Spoken, pronunciations, rate, language, $"{chapter.Subject}-l{index + 1}", $"audio/{chapter.Subject}-l{index + 1}.wav")))],
            cancellationToken);
        var mp3s = new List<byte[]>(chapters.Count);
        var next = 0;
        for (var number = 0; number < chapters.Count; number++)
        {
            var chapter = chapters[number];
            var parts = new List<(TimeSpan, WavAudio)>(chapter.Lines.Count);
            for (var index = 0; index < chapter.Lines.Count; index++)
            {
                parts.Add((TimeSpan.FromSeconds(PauseBefore(index, chapter.Lines[index], number == 0)), said[next++].Wav));
            }

            mp3s.Add(await EncodeAsync(chapter, parts, format, cancellationToken));
        }

        return mp3s;
    }

    // A chapter's clips joined with pauses and encoded once, or the kept file for the same samples reused.
    private async Task<byte[]> EncodeAsync(ScriptChapter chapter, List<(TimeSpan, WavAudio)> parts, Mp3Format format, CancellationToken cancellationToken)
    {
        var wav = WavAudio.Join(parts, 16000, 1, TimeSpan.FromSeconds(Tail)).ToWav();
        var key = ArtifactKey.Create(Kind, Version, new JsonObject
        {
            ["format"] = format.Name,
            ["channels"] = format.Channels,
            ["label"] = sensitivity?.ToString(),
        }, [ArtifactHash.Of(wav)]);
        if (await context.Artifacts.TryGetAsync(key, cancellationToken) is { } kept
            && await BoundedRead.ReadKeptAsync(context.Artifacts, kept, Mp3File.MaxBytes, cancellationToken) is { Length: > 0 } reused)
        {
            Reused++;
            return reused;
        }

        using var output = new MemoryStream();
        await encoder.EncodeMp3Async(new Mp3EncodeRequest(wav, format) { Duration = WavAudio.Read(wav).Duration }, output, cancellationToken);
        var bytes = output.ToArray();
        Encoded++;
        var qualifier = format == Mp3Format.Final ? null : "draft-" + format.Name;
        await context.Artifacts.PutAsync(new ArtifactDraft(ArtifactFolder.Renders, chapter.Subject, Kind, "audio/mpeg", bytes) { Key = key, Qualifier = qualifier, Sensitivity = sensitivity }, cancellationToken);
        return bytes;
    }

    /// <summary>A chapter's estimated length at a rate, pauses included, before any voice exists.</summary>
    /// <param name="chapter">The chapter.</param>
    /// <param name="firstChapter">Whether it is the first one heard.</param>
    /// <param name="rate">The rate.</param>
    /// <returns>The length in seconds.</returns>
    public static double Estimate(ScriptChapter chapter, bool firstChapter, double rate) =>
        chapter.Lines.Select((line, index) => PauseBefore(index, line, firstChapter) + SpeechPace.Estimate(line.Spoken, rate).TotalSeconds).Sum() + Tail;
}
