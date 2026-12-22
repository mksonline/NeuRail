using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using NeuRail.Core.Artifacts;
using NeuRail.Core.Rendering.Doodle;
using NeuRail.Core.Services;
using NeuRail.Core.Data;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.Widgets.Media.Shared;
using NeuRail.Widgets.Shared;

namespace NeuRail.Widgets.Media.Doodle;

/// <summary>
/// Doodle Video's render stage (M13.2b): checks FFmpeg and the font first (FCH8302, FCH8303, FCH8310), draws each scene
/// with its voice into one segment kept as a Renders artifact (reused by key, so a changed slide re-renders one scene),
/// gives a draft's unsampled scenes a short card, and joins the segments without re-encoding the video (R3.25).
/// </summary>
/// <param name="context">The step's context.</param>
/// <param name="encoder">The video encoder.</param>
/// <param name="renderer">The frame renderer.</param>
/// <param name="sensitivity">The label of every segment kept.</param>
internal sealed class RenderStage(IWidgetContext context, IVideoEncoder encoder, IFrameRenderer renderer, Sensitivity? sensitivity)
{
    /// <summary>The segment artifact's version: bump it when frames would come out differently.</summary>
    public const int Version = 1;

    /// <summary>The segment artifact's kind.</summary>
    public const string Kind = "segment";

    /// <summary>The largest kept segment read back for reuse (256 MB, the artifact store's own limit); a larger one is made again.</summary>
    public const long MaxSegmentBytes = 256L * 1024 * 1024;

    /// <summary>How long a draft's card for an unsampled scene lasts.</summary>
    public const double CardSec = 2;

    /// <summary>The sample rate of the silence under a card when there is no voice to match.</summary>
    private const int CardSampleRate = 16000;

    /// <summary>How many segments were rendered (not reused) in this run.</summary>
    public int Rendered { get; private set; }

    /// <summary>Checks FFmpeg's encoders and the font, raising FCH8302, FCH8303 and FCH8310 as errors.</summary>
    /// <param name="style">The style, with the theme's font.</param>
    /// <param name="findings">Where issues go.</param>
    /// <param name="cancellationToken">Cancels the checks.</param>
    /// <returns>A task.</returns>
    public async Task CheckAsync(DoodleStyle style, DeckFindings findings, CancellationToken cancellationToken)
    {
        var status = await encoder.CheckAsync(cancellationToken);
        if (!status.Found)
        {
            findings.Error(0, IssueCodes.FfmpegMissing, "FFmpeg isn't installed on this server, so Doodle Video can plan but not render.", "Install FFmpeg and put it on the PATH (Environment page), or run Preview plan.");
            return;
        }

        if (!status.Ready)
        {
            findings.Error(0, IssueCodes.EncoderMissing, $"This server's FFmpeg has {(status.VideoEncoder is null ? "no H.264" : "no AAC")} encoder.", "Install an FFmpeg build with libx264 (or OpenH264) and AAC.");
            return;
        }

        var font = await renderer.FontAsync(style, cancellationToken);
        if (font is null)
        {
            findings.Error(0, IssueCodes.FontMissing, "No TrueType font is installed on this server, so the video's text can't be lettered.", "Install a font such as Liberation Sans or DejaVu Sans, or ask an administrator to add a font folder.");
        }
        else if (style.Font is { Length: > 0 } wanted && !wanted.Equals(font, StringComparison.OrdinalIgnoreCase))
        {
            context.RaiseTrace(TraceEntry.Create(TraceKind.Decision, $"Lettered with {font}: the deck's font {wanted} isn't installed on this server."));
        }
    }

    /// <summary>A scene's segment: kept by key, else drawn and encoded with the scene's voice.</summary>
    /// <param name="scene">The timed scene.</param>
    /// <param name="clips">Its beats' voices by beat index.</param>
    /// <param name="format">The video format.</param>
    /// <param name="style">The style.</param>
    /// <param name="cancellationToken">Cancels the render.</param>
    /// <returns>The segment's bytes.</returns>
    public async Task<byte[]> SceneAsync(TimedScene scene, IReadOnlyDictionary<int, BeatVoice> clips, VideoFormat format, DoodleStyle style, CancellationToken cancellationToken)
    {
        var audio = Audio(scene, clips);
        return await SegmentAsync(scene.Draft.Scene.Id, Scene(scene), audio, format, style, cancellationToken);
    }

    /// <summary>A card for a scene a draft doesn't render: its title on a clean board, with silence.</summary>
    /// <param name="scene">The scene.</param>
    /// <param name="number">Its number in the video.</param>
    /// <param name="format">The video format.</param>
    /// <param name="style">The style.</param>
    /// <param name="sampleRate">The voice's sample rate, so the join's audio matches.</param>
    /// <param name="channels">The voice's channels.</param>
    /// <param name="cancellationToken">Cancels the render.</param>
    /// <returns>The segment's bytes.</returns>
    public Task<byte[]> CardAsync(PlannedScene scene, int number, VideoFormat format, DoodleStyle style, int? sampleRate, int? channels, CancellationToken cancellationToken)
    {
        var card = new DoodleScene(scene.Id, [], [], TimeSpan.FromSeconds(CardSec)) { Card = $"{number}. {scene.Title}\nnot in this draft" };
        var silence = WavAudio.Silence(TimeSpan.FromSeconds(CardSec), sampleRate ?? CardSampleRate, channels ?? 1);
        return SegmentAsync(scene.Id + "-card", card, silence, format, style, cancellationToken);
    }

    /// <summary>Joins the segments, with music and captions when given.</summary>
    /// <param name="segments">The segments, in order.</param>
    /// <param name="music">The music, or null.</param>
    /// <param name="captions">The SRT text, or null.</param>
    /// <param name="duration">The video's length.</param>
    /// <param name="cancellationToken">Cancels the join.</param>
    /// <returns>The video's bytes.</returns>
    public async Task<byte[]> JoinAsync(IReadOnlyList<byte[]> segments, VideoMusic? music, string? captions, double duration, CancellationToken cancellationToken)
    {
        using var output = new MemoryStream();
        await encoder.JoinAsync(new VideoJoinRequest([.. segments.Select(segment => (ReadOnlyMemory<byte>)segment)], music, captions) { Duration = TimeSpan.FromSeconds(duration) }, output, cancellationToken);
        return output.ToArray();
    }

    /// <summary>The doodle scene of a timed scene: its elements, each revealed in the beat that draws it.</summary>
    /// <param name="scene">The timed scene.</param>
    /// <returns>The scene.</returns>
    internal static DoodleScene Scene(TimedScene scene)
    {
        var reveals = new List<DoodleReveal>();
        var drawn = new HashSet<string>(StringComparer.Ordinal);
        foreach (var beat in scene.Beats)
        {
            var ids = beat.Plan.Draw.Where(drawn.Add).ToList();
            if (ids.Count == 0)
            {
                continue;
            }

            // The beat's drawing time is shared out in order among the parts it draws.
            var share = beat.DrawSec / ids.Count;
            for (var index = 0; index < ids.Count; index++)
            {
                var from = beat.StartSec + (index * share);
                reveals.Add(new DoodleReveal(ids[index], TimeSpan.FromSeconds(from), TimeSpan.FromSeconds(from + share)));
            }
        }

        // HIGHLIGHT: an accent mark under (or around) each named word as it is said.
        var marks = EmphasisMarks.For(scene, DoodleScene.MaxElements - scene.Draft.Elements.Count);
        reveals.AddRange(marks.Select(mark => mark.Reveal));
        return new DoodleScene(scene.Draft.Scene.Id, [.. scene.Draft.Elements, .. marks.Select(mark => mark.Element)], reveals, TimeSpan.FromSeconds(scene.DurationSec));
    }

    /// <summary>The scene's voice: each beat's clip at its start, silence between, padded to the scene's length.</summary>
    /// <param name="scene">The timed scene.</param>
    /// <param name="clips">The beats' voices.</param>
    /// <returns>The audio.</returns>
    internal static WavAudio Audio(TimedScene scene, IReadOnlyDictionary<int, BeatVoice> clips)
    {
        var parts = new List<(TimeSpan SilenceBefore, WavAudio Clip)>();
        var at = 0.0;
        for (var index = 0; index < scene.Beats.Count; index++)
        {
            if (clips.TryGetValue(index, out var voice))
            {
                var beat = scene.Beats[index];
                parts.Add((TimeSpan.FromSeconds(Math.Max(0, beat.StartSec - at)), voice.Wav));
                at = beat.StartSec + voice.Wav.Duration.TotalSeconds;
            }
        }

        var trailing = TimeSpan.FromSeconds(Math.Max(0, scene.DurationSec - at));
        var first = clips.Values.FirstOrDefault()?.Wav;
        return WavAudio.Join(parts, first?.SampleRate ?? CardSampleRate, first?.Channels ?? 1, trailing);
    }

    /// <summary>What a segment depends on, written out so its key changes whenever a frame or the sound would.</summary>
    /// <param name="scene">The scene.</param>
    /// <param name="audio">Its audio.</param>
    /// <param name="format">The format.</param>
    /// <param name="style">The style.</param>
    /// <param name="sensitivityLabel">The label the segment is kept under.</param>
    /// <returns>The key.</returns>
    internal static ArtifactKey Key(DoodleScene scene, WavAudio audio, VideoFormat format, DoodleStyle style, Sensitivity? sensitivityLabel = null)
    {
        var text = new StringBuilder();
        void Add(FormattableString part) => text.Append(part.ToString(CultureInfo.InvariantCulture)).Append('\n');

        Add($"{scene.Id}|{scene.Duration.Ticks}|{scene.Card}");
        foreach (var element in scene.Elements)
        {
            Add($"e|{element.Id}|{element.Kind}|{element.Bounds.X}|{element.Bounds.Y}|{element.Bounds.W}|{element.Bounds.H}|{element.FontSize}|{element.TextInk}");
            foreach (var stroke in element.Strokes)
            {
                Add($"s|{stroke.Width}|{stroke.Ink}|{stroke.Closed}|{stroke.Hatch}|{string.Join(';', stroke.Points.Select(point => FormattableString.Invariant($"{point.X:0.##},{point.Y:0.##}")))}");
            }

            foreach (var label in element.Labels)
            {
                Add($"l|{label.Text}|{label.X}|{label.Y}|{label.Size}|{label.Anchor}|{label.Ink}");
            }

            foreach (var line in element.Lines)
            {
                Add($"t|{line}");
            }

            if (element.Image is { } image)
            {
                Add($"i|{image.MediaType}|{ArtifactHash.Of(image.Content.Span)}");
            }
        }

        foreach (var reveal in scene.Reveals)
        {
            Add($"r|{reveal.Element}|{reveal.From.Ticks}|{reveal.To.Ticks}");
        }

        return ArtifactKey.Create(Kind, Version, new JsonObject
        {
            ["scene"] = ArtifactHash.OfText(text.ToString()),
            ["audio"] = ArtifactHash.Of(audio.Samples.Span),
            ["sampleRate"] = audio.SampleRate,
            ["format"] = $"{format.Width}x{format.Height}@{format.Fps}",
            ["simplified"] = style.Simplified,
            ["hand"] = style.Hand,
            ["badge"] = style.Badge,
            ["accent"] = style.Accent,
            ["font"] = style.Font,
            ["label"] = sensitivityLabel?.ToString(), // a segment made under a lower label is never reused for a higher one
        });
    }

    private async Task<byte[]> SegmentAsync(string subject, DoodleScene scene, WavAudio audio, VideoFormat format, DoodleStyle style, CancellationToken cancellationToken)
    {
        var key = Key(scene, audio, format, style, sensitivity);
        if (await context.Artifacts.TryGetAsync(key, cancellationToken) is { } kept && await ReadAsync(kept, cancellationToken) is { } reused)
        {
            return reused;
        }

        using var output = new MemoryStream();
        var request = new VideoSegmentRequest(format, audio.ToWav(), scene.Duration, style.Simplified);
        await encoder.EncodeSegmentAsync(request, renderer.RenderAsync(scene, format, style, cancellationToken), output, cancellationToken);
        var bytes = output.ToArray();
        Rendered++;
        await context.Artifacts.PutAsync(new ArtifactDraft(ArtifactFolder.Renders, subject, Kind, "video/mp4", bytes) { Key = key, Sensitivity = sensitivity }, cancellationToken);
        return bytes;
    }

    private async Task<byte[]?> ReadAsync(ArtifactRef kept, CancellationToken cancellationToken) =>
        await BoundedRead.ReadKeptAsync(context.Artifacts, kept, MaxSegmentBytes, cancellationToken) is { Length: > 0 } bytes ? bytes : null;
}
