using System.Text;
using NeuRail.Core.Artifacts;
using NeuRail.Core.Data;
using NeuRail.Core.Rendering.Doodle;
using NeuRail.Core.Runs;
using NeuRail.Core.Services;
using NeuRail.Core.Storyboards;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.Widgets.Media.Doodle;
using NeuRail.Widgets.Media.Shared;
using NeuRail.Widgets.Shared;
using NeuRail.Widgets.Stores;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Media;

/// <summary>
/// Turns a deck package from Presentation into a whiteboard ("doodle") video narrated by a voice (R3.12–R3.16, M13.2):
/// one scene per slide, each beat drawn while the voice says it, with captions and a render plan. An optional video
/// storyboard adds an intro, an outro, extra scenes and SPECIAL instructions. Every choice is rule-based (no model): which
/// part a sentence talks about is a decision the user can correct in the Decisions tab.
/// </summary>
[Widget(TypeId, "Doodle Video", "Media", Icon = "Movie", DraftProfile = "960×540 at 15 fps, simplified strokes, local voice, no music, sampled scenes",
    Description = "Makes a whiteboard video with a voice and captions from a deck package, drawing each point as it is said.")]
[Requires("ffmpeg", Purpose = "Encodes the video.", Alternative = "Install FFmpeg on the server and put it on the PATH.")]
[Requires("flite", Optional = true, Purpose = "The local voice.", Alternative = "Choose an OpenAI-compatible speech credential as the Voice source.")]
public sealed class DoodleVideoWidget : WidgetBase
{
    /// <summary>The widget's type id.</summary>
    public const string TypeId = "flowchemy.doodle-video";

    /// <summary>The largest video storyboard file, in bytes.</summary>
    public const int MaxStoryboardBytes = 20 * 1024 * 1024;

    /// <summary>The largest music file read, in bytes (50 MB).</summary>
    public const int MaxMusicBytes = 50 * 1024 * 1024;

    /// <summary>How far the music sits under the voice, in dB.</summary>
    public const double MusicDuckDb = -18;

    /// <summary>The version of the render plan: raise it when the same inputs give a different plan.</summary>
    public const int PlanVersion = 1;

    private const string VideoExtension = ".mp4";
    private const string CaptionsExtension = ".srt";
    private const string PlanExtension = ".plan.json";

    /// <summary>The deck package from Presentation.</summary>
    [Input("Deck", Description = "The deck package from Presentation's Deck output.")]
    public Input<DeckPackage> Deck { get; } = new();

    /// <summary>Video storyboard text from another widget, instead of a video storyboard file.</summary>
    [Input("Video storyboard text", Required = false, Description = "A VIDEO storyboard as text; leave the Video storyboard file empty then.")]
    public Input<string> VideoStoryboardText { get; } = new();

    /// <summary>The saved video's path.</summary>
    [Output("Path", Description = "The path of the saved .mp4 inside the store.")]
    public Output<string> SavedPath { get; } = new();

    /// <summary>The saved captions' path.</summary>
    [Output("Captions path", Description = "The path of the saved .srt captions; empty when Captions is off.")]
    public Output<string> CaptionsPath { get; } = new();

    /// <summary>The saved render plan's path.</summary>
    [Output("Render plan path", Description = "The path of the saved render plan (.plan.json).")]
    public Output<string> RenderPlanPath { get; } = new();

    /// <summary>The document store, as <c>$store:Name</c>; empty for the deck's store.</summary>
    [Property("Store", Editor = Editors.Store, Placeholder = "The deck's store",
        Description = "The store with the video storyboard and music; the video is saved here. Empty: the deck's store.")]
    public string? Store { get; set; }

    /// <summary>The video storyboard file in the store: .docx, .txt or .md.</summary>
    [Property("Video storyboard", Editor = Editors.Path, Placeholder = "e.g. Decks/video.docx",
        Description = "An optional VIDEO storyboard (.docx, .txt or .md) with Intro, Outro, SCENE blocks and SPECIAL instructions.")]
    public string? VideoStoryboard { get; set; }

    /// <summary>Background music in the store: .mp3, .wav or .m4a.</summary>
    [Property("Music", Editor = Editors.Path, Placeholder = "e.g. Music/calm.mp3", Description = "Optional background music (.mp3, .wav or .m4a), looped about 18 dB under the voice, with fades, and silent in No music scenes. Not in drafts.")]
    public string? Music { get; set; }

    /// <summary>The voice's gender; the exact voice is picked per engine and language.</summary>
    [Property("Voice", Description = "A female or male voice; the exact voice depends on the voice source and the deck's language.")]
    public VoiceGender Voice { get; set; } = VoiceGender.Female;

    /// <summary>An OpenAI-compatible speech credential; empty for the local voice.</summary>
    [Property("Voice source", Description = "Empty: the local voice (Flite). Or an OpenAI-compatible credential with a speech endpoint; Confidential decks need a local one.")]
    public CredentialRef VoiceSource { get; set; }

    /// <summary>Whether to make captions.</summary>
    [Property("Captions", Description = "An .srt file beside the video, and a subtitle track in it.")]
    public bool Captions { get; set; } = true;

    /// <summary>The video's target length in minutes; empty for the natural pace.</summary>
    [Property("Target minutes", Min = 0.5, Max = 60, Placeholder = "Natural pace",
        Description = "The speaking rate changes within ±10 % to come near it; the text is never cut. A video storyboard's Length wins.")]
    public double? TargetMinutes { get; set; }

    /// <summary>The video's path in the store; empty for the deck's name with <c>.doodle.mp4</c>.</summary>
    [Property("Save as", Editor = Editors.Path, Placeholder = "e.g. Decks/steering-q3.doodle.mp4",
        Description = "The video's name; its captions and render plan share it. Empty: the deck's name with .doodle.mp4.")]
    public string? SaveAs { get; set; }

    /// <summary>What to do when the video's name is taken.</summary>
    [Property("If the file exists", Description = "A file is never overwritten: add a number to the names, or stop with an error.")]
    public ExistingFile IfExists { get; set; } = ExistingFile.AddNumber;

    /// <summary>
    /// The least sensitive the video and everything kept for it can be: a deck labelled Confidential (or this floor) never
    /// goes to a hosted voice (FCH8311). Public sets no floor; the deck's own label still counts.
    /// </summary>
    [Property("Sensitivity floor", Group = PropertyGroup.Advanced,
        Description = "The least sensitive the video and its clips can be. Confidential keeps the words on a local voice. Public sets no floor.")]
    public Sensitivity Floor { get; set; } = Sensitivity.Public;

    /// <summary>The user's corrections of which part a sentence talks about, made in the Decisions tab (DEC-093).</summary>
    [Property("Corrections", Group = PropertyGroup.Advanced, Description = "Your corrections of which part each sentence draws, made in the Decisions tab. Each applies while its sentence is unchanged.")]
    public IReadOnlyList<Override> Overrides { get; set; } = [];

    /// <inheritdoc />
    public override IEnumerable<ValidationIssue> Validate()
    {
        if (StoreField.Check(Store, "store") is { } issue)
        {
            yield return issue;
        }

        foreach (var (value, path, extensions) in new[]
        {
            (VideoStoryboard, "videoStoryboard", new[] { ".docx", ".txt", ".md" }),
            (Music, "music", [".mp3", ".wav", ".m4a"]),
        })
        {
            if (!string.IsNullOrWhiteSpace(value) && !extensions.Contains(Path.GetExtension(value.Trim()).ToLowerInvariant()))
            {
                yield return ValidationIssue.Error(IssueCodes.InvalidPropertyValue, $"\"{value.Trim()}\" isn't a {string.Join(", ", extensions)} file.", $"Pick a {string.Join(" or ", extensions)} file.").AtPath(path);
            }
        }

        if (TargetMinutes is { } minutes && (double.IsNaN(minutes) || minutes < 0.5 || minutes > VideoInstructions.MaxMinutes))
        {
            yield return ValidationIssue.Error(IssueCodes.InvalidPropertyValue, "Target minutes is between 0.5 and 60.", "Set a length between 0.5 and 60 minutes, or leave it empty for the natural pace.").AtPath("targetMinutes");
        }

        var saveAs = StoreField.Normalize(SaveAs);
        if (saveAs.Length > 0 && Path.GetExtension(saveAs).Length > 0 && !saveAs.EndsWith(VideoExtension, StringComparison.OrdinalIgnoreCase))
        {
            yield return ValidationIssue.Error(IssueCodes.InvalidPropertyValue, "\"Save as\" names an .mp4 file.", "End the name in .mp4, or leave the extension out.").AtPath("saveAs");
        }
    }

    /// <inheritdoc />
    protected override async Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        var deck = context.Get(Deck)!; // a required input: the context throws when it has no value
        var mode = context.Run.Mode;
        var stores = context.Services.GetRequiredService<IDocumentStores>();
        var store = StoreField.NameOf(Store) ?? deck.Store;
        var findings = new DeckFindings(Overrides);
        // The deck's label comes from its kept pieces; when Presentation couldn't keep its manifest, the label is unknown and
        // the deck counts as Confidential, so its words never reach a hosted voice by mistake (FCH8311 fails closed).
        var labelKnown = deck.Pieces.Any(piece => piece.Kind == "manifest" && string.Equals(piece.Subject, deck.Subject, StringComparison.Ordinal));
        var sensitivity = Label(labelKnown ? deck.Pieces.Select(piece => piece.Sensitivity).Max() : Sensitivity.Confidential);
        if (!labelKnown)
        {
            context.RaiseTrace(TraceEntry.Create(TraceKind.Decision, "The deck package wasn't kept, so its label is unknown: the video treats the deck as Confidential."));
        }
        var language = deck.Manifest.Deck.Language;

        // Plan: scenes, beats, matching, layout and strokes; the same for drafts and finals (DEC-089).
        var video = await ReadVideoStoryboardAsync(context, stores, store, findings, cancellationToken);
        var headerIssues = new List<ValidationIssue>();
        var header = video is null ? new VideoHeader(null, null, null) : VideoInstructions.Header(video, headerIssues);
        headerIssues.ForEach(found => findings.Add(0, found));
        var scenes = new SceneListBuilder(findings).Build(deck.Manifest, video, header);
        var planner = new ScenePlanner(new DeckReader(deck, context.Artifacts), findings, simplified: mode == RunMode.Draft);
        var drafts = new List<SceneDraft>(scenes.Count);
        foreach (var scene in scenes)
        {
            drafts.Add(await planner.PlanAsync(scene, deck.Manifest.Deck.Title, cancellationToken));
        }

        var accent = Accent(deck.Manifest.Deck.Theme.Accent, findings);
        var targetSec = Target(header, findings) * 60;
        var rate = TimingPlanner.ChooseRate(drafts, targetSec);
        await StopOnErrorsAsync(context, findings, sensitivity, cancellationToken);
        var chosen = mode == RunMode.Draft ? Sample(context, drafts, findings) : drafts;
        var family = Family(deck);

        if (mode == RunMode.PlanPreview)
        {
            // A plan preview shows the scene strip and the script with estimated timings; no voice, nothing saved (DEC-089).
            var estimated = TimingPlanner.Lay(chosen, (draft, index) => TimingPlanner.Estimated(draft.Beats[index].Beat.Spoken, TimingPlanner.SceneRate(draft.Scene, rate)));
            await KeepPlanAsync(context, estimated, Plan(estimated, TimingPlanner.Length(estimated), "plan", rate, null, null, null), accent, sensitivity, cancellationToken);
            await KeepInferencesAsync(context, findings, sensitivity, cancellationToken);
            findings.Report(context);
            context.Set(SavedPath, string.Empty);
            context.Set(CaptionsPath, string.Empty);
            context.Set(RenderPlanPath, string.Empty);
            context.Publish(ScenePreview.Script(estimated, estimated: true), $"Plan preview ({estimated.Count} scenes): nothing saved");
            return;
        }

        // FFmpeg and a font first, so a server that can't render fails before any voice is made (FCH8302, FCH8303, FCH8310).
        var format = mode == RunMode.Final ? VideoFormat.Final : VideoFormat.Draft;
        var style = new DoodleStyle(Simplified: mode != RunMode.Final, Hand: mode == RunMode.Final, Badge: mode == RunMode.Final ? null : "DRAFT")
        {
            Accent = accent,
            Font = deck.Manifest.Deck.Theme.Font,
        };
        var render = new RenderStage(context, context.Services.GetRequiredService<IVideoEncoder>(), context.Services.GetRequiredService<IFrameRenderer>(), sensitivity);
        await render.CheckAsync(style, findings, cancellationToken);
        await StopOnErrorsAsync(context, findings, sensitivity, cancellationToken);
        var music = mode == RunMode.Final ? await ReadMusicAsync(stores, store, findings, cancellationToken) : null;

        // Voice per beat, kept as artifacts; then timing from the measured clips.
        var voices = new VoiceStage(context, findings, sensitivity);
        var source = VoiceSource.IsEmpty ? SpeechSource.Local : new SpeechSource(VoiceSource);
        await voices.ChooseAsync(source, Voice, language, mode == RunMode.Draft, cancellationToken);
        await StopOnErrorsAsync(context, findings, sensitivity, cancellationToken);
        var clips = new Dictionary<(string Scene, int Beat), BeatVoice>();
        foreach (var draft in chosen)
        {
            for (var index = 0; index < draft.Beats.Count; index++)
            {
                var spoken = draft.Beats[index].Beat.Spoken;
                if (spoken.Length > 0)
                {
                    clips[(draft.Scene.Id, index)] = await voices.SayAsync(spoken, draft.Scene.Special.Pronunciations, TimingPlanner.SceneRate(draft.Scene, rate), language, $"{draft.Scene.Id}-b{index + 1}", ClipName(draft.Scene, index), cancellationToken);
                }
            }
        }

        var timed = TimingPlanner.Lay(chosen, (draft, index) => clips.TryGetValue((draft.Scene.Id, index), out var clip) ? clip.Audio : new BeatAudio(TimeSpan.Zero, [], null));
        if (mode == RunMode.Draft)
        {
            timed = WithCards(drafts, timed);
        }

        var length = mode == RunMode.Draft ? DraftLength(drafts, timed) : TimingPlanner.Length(timed);
        if (voices.Estimated)
        {
            findings.Info(0, IssueCodes.TimingsEstimated, $"\"{voices.Engine!.Name}\" gives no word timings, so captions and highlights are timed from the text.", "Nothing to do; a voice source that reports word timings makes them exact.");
        }

        if (mode == RunMode.Final && TimingPlanner.Missed(length, targetSec))
        {
            findings.Warning(0, IssueCodes.LengthMissed, $"The video is {ScenePreview.Clock(length)} long, not the {ScenePreview.Clock(targetSec!.Value)} asked for, even at {rate:0.##}× the natural pace.", "Shorten or lengthen the SAY text, or change Target minutes.");
        }

        var srt = Captions ? CaptionWriter.Srt(CaptionWriter.Captions(timed)) : null;
        var timings = voices.Estimated ? "estimated" : "engine";
        var plan = Plan(timed, length, mode == RunMode.Final ? "final" : $"draft-{VideoFormat.Draft.Name}", rate, voices, timings, null);
        await KeepPlanAsync(context, timed, plan, accent, sensitivity, cancellationToken);
        if (srt is not null)
        {
            await context.Artifacts.PutAsync(ArtifactDraft.Text(ArtifactFolder.Renders, "video", "captions", srt, "application/x-subrip") with { Sensitivity = sensitivity }, cancellationToken);
        }

        await KeepInferencesAsync(context, findings, sensitivity, cancellationToken);
        findings.Report(context);

        // One segment per scene (a card for each scene a draft leaves out), kept and reused; joined without re-encoding.
        var segments = new List<byte[]>();
        var bySceneId = timed.ToDictionary(scene => scene.Draft.Scene.Id, StringComparer.Ordinal);
        var firstClip = clips.Values.FirstOrDefault()?.Wav;
        for (var index = 0; index < drafts.Count; index++)
        {
            var scene = drafts[index].Scene;
            if (bySceneId.TryGetValue(scene.Id, out var shown))
            {
                var sceneClips = clips.Where(pair => pair.Key.Scene == scene.Id).ToDictionary(pair => pair.Key.Beat, pair => pair.Value);
                segments.Add(await render.SceneAsync(shown, sceneClips, format, style, cancellationToken));
            }
            else if (mode == RunMode.Draft)
            {
                segments.Add(await render.CardAsync(scene, index + 1, format, style, firstClip?.SampleRate, firstClip?.Channels, cancellationToken));
            }
        }

        // Music (finals only) loops under the voice, muted in No music scenes; FFmpeg refusing it costs the music, not the video.
        var videoMusic = music is { } found ? new VideoMusic(found.Content, found.Extension, MusicDuckDb, Muted(timed)) : null;
        byte[] videoBytes;
        try
        {
            videoBytes = await render.JoinAsync(segments, videoMusic, srt, length, cancellationToken);
        }
        catch (WidgetException) when (videoMusic is not null)
        {
            context.ReportIssue(ValidationIssue.Warning(IssueCodes.MusicUnreadable, $"FFmpeg couldn't read the music \"{Music}\", so the video has no music.", "Use an MP3, WAV or M4A under 50 MB and 30 minutes."));
            videoBytes = await render.JoinAsync(segments, null, srt, length, cancellationToken);
        }

        context.RaiseTrace(TraceEntry.Create(TraceKind.Decision, $"Voice ({voices.Engine?.Name}): {voices.CharactersSent} characters sent for {voices.ClipsMade} beats, {voices.ClipsReused} beats reused. Rendered {render.Rendered} of {segments.Count} segments; the rest were reused."));

        // Save the family: the video, its captions and its render plan.
        var files = new List<(string Extension, byte[] Content)> { (VideoExtension, videoBytes) };
        if (srt is not null)
        {
            files.Add((CaptionsExtension, Encoding.UTF8.GetBytes(srt)));
        }

        files.Add((PlanExtension, Encoding.UTF8.GetBytes(plan.ToJson())));
        var paths = await StoreFileSaver.SaveFamilyAsync(stores, store, family, files, IfExists, mode, cancellationToken);
        context.Set(SavedPath, paths[0]);
        context.Set(CaptionsPath, srt is null ? string.Empty : paths[1]);
        context.Set(RenderPlanPath, paths[^1]);
        context.Publish(ScenePreview.Script(timed, estimated: false), $"{string.Join(", ", paths)} ({timed.Count} scenes, {ScenePreview.Clock(length)})");
    }

    /// <summary>The family's path in the store: Save as without <c>.mp4</c>, or the deck's name with <c>.doodle</c>.</summary>
    /// <param name="deck">The deck.</param>
    /// <returns>The family's stem.</returns>
    internal string Family(DeckPackage deck)
    {
        var saveAs = StoreField.Normalize(SaveAs);
        if (saveAs.Length > 0)
        {
            var (stem, extension) = StoreFileSaver.Split(saveAs);
            return extension.Equals(VideoExtension, StringComparison.OrdinalIgnoreCase) ? stem : saveAs;
        }

        var deckPath = StoreField.Normalize(deck.DeckPath);
        return (deckPath.Length > 0 ? StoreFileSaver.Split(deckPath).Stem : deck.Subject) + ".doodle";
    }

    // A draft's video: each sampled scene starts after the cards of the scenes before it that the draft leaves out.
    private static List<TimedScene> WithCards(IReadOnlyList<SceneDraft> drafts, IReadOnlyList<TimedScene> timed)
    {
        var byId = timed.ToDictionary(scene => scene.Draft.Scene.Id, StringComparer.Ordinal);
        var shifted = new List<TimedScene>(timed.Count);
        var at = 0.0;
        foreach (var draft in drafts)
        {
            if (byId.TryGetValue(draft.Scene.Id, out var scene))
            {
                shifted.Add(scene with { StartSec = Math.Round(at, 3) });
                at += scene.DurationSec;
            }
            else
            {
                at += RenderStage.CardSec;
            }
        }

        return shifted;
    }

    private static double DraftLength(IReadOnlyList<SceneDraft> drafts, IReadOnlyList<TimedScene> timed) =>
        timed.Sum(scene => scene.DurationSec) + ((drafts.Count - timed.Count) * RenderStage.CardSec);

    // The clip's name in the render plan (§12 D1): audio/s03-b1.wav for a slide, audio/intro-b1.wav otherwise.
    private static string ClipName(PlannedScene scene, int index) =>
        $"audio/{(scene.Kind == SceneKind.Slide && scene.Slide is { } slide ? $"s{slide:00}" : scene.Id)}-b{index + 1}.wav";

    // The higher of a label and the floor; Public is no floor.
    private Sensitivity? Label(Sensitivity? found) =>
        Floor == Sensitivity.Public ? found : found is null || found < Floor ? Floor : found;

    // The target in minutes: the video storyboard's Length wins over Target minutes (§12 D13, FCH8316).
    private double? Target(VideoHeader header, DeckFindings findings)
    {
        if (header.LengthMinutes is { } length && TargetMinutes is { } target && Math.Abs(length - target) > 0.01)
        {
            findings.Info(0, IssueCodes.LengthFromStoryboard, $"The video storyboard asks for {length:0.#} minutes, so Target minutes ({target:0.#}) isn't used.", "Change the storyboard's Length, or remove it to use Target minutes.");
        }

        return header.LengthMinutes ?? TargetMinutes;
    }

    // The scenes a draft renders (DEC-089): the run's sample over the scenes, flagged scenes first.
    private static List<SceneDraft> Sample(IWidgetContext context, List<SceneDraft> drafts, DeckFindings findings)
    {
        var flagged = findings.Issues.Where(found => found.Issue.Severity >= IssueSeverity.Warning).Select(found => found.Slide).ToHashSet();
        var candidates = drafts.Select((draft, index) => new SampleCandidate(index + 1, draft.Scene.SampleKind) { Flagged = draft.Scene.Slide is { } slide && flagged.Contains(slide) }).ToList();
        var picked = Sampling.Pick(candidates, context.Run.Sample).ToHashSet();
        return [.. drafts.Where((_, index) => picked.Contains(index + 1))];
    }

    // The deck's accent, darkened until it has 3:1 contrast on the white board (§12 D14).
    private static string Accent(string? accent, DeckFindings findings)
    {
        var fallback = DoodleStyle.Final.Accent;
        if (accent is not { Length: 7 } || accent[0] != '#' || !int.TryParse(accent.AsSpan(1), System.Globalization.NumberStyles.HexNumber, null, out var rgb))
        {
            return fallback;
        }

        var (r, g, b) = ((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
        var darkened = false;
        while (Contrast(r, g, b) < 3 && r + g + b > 0)
        {
            (r, g, b) = ((int)(r * 0.9), (int)(g * 0.9), (int)(b * 0.9));
            darkened = true;
        }

        var result = $"#{r:X2}{g:X2}{b:X2}";
        if (darkened)
        {
            findings.Decide(new Inference("video.accent", "accent-contrast", $"Is the deck's accent {accent} readable on a white board?", result, "rule:contrast-3to1@1")
            {
                Confidence = 0.9,
                Evidence = [new InferenceEvidence("theme", accent)],
                Anchor = ArtifactHash.OfText(accent),
            });
        }

        return result;
    }

    private static double Contrast(int r, int g, int b)
    {
        static double Linear(int channel) => channel / 255.0 is var c && c <= 0.03928 ? c / 12.92 : Math.Pow((channel / 255.0 + 0.055) / 1.055, 2.4);
        var luminance = (0.2126 * Linear(r)) + (0.7152 * Linear(g)) + (0.0722 * Linear(b));
        return 1.05 / (luminance + 0.05);
    }

    // The render plan (§12 D1).
    private RenderPlan Plan(IReadOnlyList<TimedScene> timed, double length, string quality, double rate, VoiceStage? voices, string? timings, string? output)
    {
        var format = quality == "final" ? VideoFormat.Final : VideoFormat.Draft;
        return new RenderPlan
        {
            Quality = quality,
            DurationSec = Math.Round(length, 3),
            Scenes = [.. timed.Select(scene => new RenderScene
            {
                Id = scene.Draft.Scene.Id,
                Slide = scene.Draft.Scene.Slide,
                Title = scene.Draft.Scene.Title,
                StartSec = scene.StartSec,
                DurationSec = scene.DurationSec,
                HoldSec = scene.HoldSec,
                Segment = quality == "plan" ? null : $"segments/{scene.Draft.Scene.Id}.mp4",
                Beats = [.. scene.Beats.Select(beat => new RenderBeat
                {
                    Draw = beat.Plan.Draw.Count == 0 ? null : string.Join(", ", beat.Plan.Draw),
                    Emphasis = beat.Emphasis.Count == 0 ? null : [.. beat.Emphasis.Select(emphasis => emphasis.Text)],
                    EmphasisSec = beat.Emphasis.Count == 0 ? null : [.. beat.Emphasis.Select(emphasis => Math.Round(scene.StartSec + emphasis.AtSec, 3))],
                    Audio = beat.Audio.Clip,
                    StartSec = Math.Round(scene.StartSec + beat.StartSec, 3),
                    DurationSec = beat.DurationSec,
                    DrawSec = beat.DrawSec,
                    Text = beat.Plan.Beat.Spoken.Length == 0 ? null : beat.Plan.Beat.Spoken,
                })],
            })],
            Voice = new RenderVoice
            {
                Gender = Voice.ToString().ToLowerInvariant(),
                Id = voices?.Voice?.Id,
                Rate = rate,
                Engine = voices?.Engine?.Name,
                Timings = timings,
            },
            Music = string.IsNullOrWhiteSpace(Music) || quality != "final" ? null : new RenderMusic { File = StoreField.Normalize(Music) },
            Output = new RenderOutput { Width = format.Width, Height = format.Height, Fps = format.Fps, Captions = Captions, File = output },
        };
    }

    // The scene strip (SVG) and the render plan are kept as artifacts, for the Step Inspector and the Artifacts view.
    private static async Task KeepPlanAsync(IWidgetContext context, IReadOnlyList<TimedScene> timed, RenderPlan plan, string accent, Sensitivity? sensitivity, CancellationToken cancellationToken)
    {
        await context.Artifacts.PutAsync(ArtifactDraft.Text(ArtifactFolder.Renders, "video", "scene-strip", ScenePreview.Svg(timed, accent), "image/svg+xml") with { Sensitivity = sensitivity }, cancellationToken);
        await context.Artifacts.PutAsync(ArtifactDraft.Text(ArtifactFolder.Renders, "video", "render-plan", plan.ToJson(), "application/json") with { Sensitivity = sensitivity }, cancellationToken);
    }

    private static async Task KeepInferencesAsync(IWidgetContext context, DeckFindings findings, Sensitivity? sensitivity, CancellationToken cancellationToken)
    {
        foreach (var (subject, inferences) in findings.Inferences)
        {
            await context.Artifacts.PutAsync(Inferences.Draft(subject, inferences) with { Sensitivity = sensitivity }, cancellationToken);
        }
    }

    // Keeps the decisions made so far and reports the issues; the first error stops the run.
    private static async Task StopOnErrorsAsync(IWidgetContext context, DeckFindings findings, Sensitivity? sensitivity, CancellationToken cancellationToken)
    {
        if (findings.HasErrors)
        {
            await KeepInferencesAsync(context, findings, sensitivity, cancellationToken);
            findings.Report(context);
        }
    }

    // The video storyboard from the Video storyboard file or the linked text, or null for none; both is an error (FCH8003).
    private async Task<StoryboardDocument?> ReadVideoStoryboardAsync(IWidgetContext context, IDocumentStores stores, string store, DeckFindings findings, CancellationToken cancellationToken)
    {
        var linked = context.IsLinked(VideoStoryboardText) ? context.Get(VideoStoryboardText) : null;
        var hasFile = !string.IsNullOrWhiteSpace(VideoStoryboard);
        if (hasFile && linked is not null)
        {
            const string message = "Doodle Video got both a video storyboard file and video storyboard text.";
            const string recommendation = "Clear the Video storyboard file, or unlink Video storyboard text.";
            context.ReportIssue(ValidationIssue.Error(IssueCodes.StoryboardMissing, message, recommendation));
            throw new WidgetException(message, recommendation);
        }

        string? text = linked;
        if (hasFile)
        {
            var path = StoreField.Normalize(VideoStoryboard);
            using var copy = await ReadAllAsync(stores, store, path, cancellationToken);
            if (path.EndsWith(".docx", StringComparison.OrdinalIgnoreCase))
            {
                text = (await context.Services.GetRequiredService<IStoryboardFileReader>().ReadAsync(copy, path[(path.LastIndexOf('/') + 1)..], cancellationToken)).Text;
            }
            else
            {
                using var reader = new StreamReader(copy, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                text = await reader.ReadToEndAsync(cancellationToken);
            }
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var read = StoryboardParser.Parse(text);
        foreach (var issue in read.Issues)
        {
            findings.Add(0, issue);
        }

        if (read.Document.Kind != StoryboardKind.Video)
        {
            findings.Error(0, IssueCodes.StoryboardSyntax, $"This is a {read.Document.Kind.ToString().ToUpperInvariant()} storyboard; Doodle Video reads VIDEO storyboards.", "Start the storyboard with the line VIDEO, or link it to the widget it was written for.");
        }

        return read.Document;
    }

    // Reads the video storyboard from the store.
    private static async Task<MemoryStream> ReadAllAsync(IDocumentStores stores, string store, string path, CancellationToken cancellationToken)
    {
        byte[]? bytes;
        try
        {
            bytes = await ReadCappedAsync(stores, store, path, MaxStoryboardBytes, cancellationToken);
        }
        catch (FileNotFoundException)
        {
            throw new WidgetException($"The store has no video storyboard \"{path}\".", "Fix the Video storyboard path, or copy the file into the store.");
        }

        return bytes is null ? throw new WidgetException($"\"{path}\" is larger than {MaxStoryboardBytes / (1024 * 1024)} MB.", "Shorten the video storyboard.") : new MemoryStream(bytes, 0, bytes.Length, writable: false, publiclyVisible: true);
    }

    // The music file, or null with FCH8309 when it is missing, unreadable or too large.
    private async Task<(byte[] Content, string Extension)?> ReadMusicAsync(IDocumentStores stores, string store, DeckFindings findings, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(Music))
        {
            return null;
        }

        var path = StoreField.Normalize(Music);
        const string recommendation = "Use an MP3, WAV or M4A under 50 MB and 30 minutes.";
        try
        {
            if (await ReadCappedAsync(stores, store, path, MaxMusicBytes, cancellationToken) is not { } bytes)
            {
                findings.Warning(0, IssueCodes.MusicUnreadable, $"The music \"{path}\" is larger than {MaxMusicBytes / (1024 * 1024)} MB, so the video has no music.", recommendation);
                return null;
            }

            var dot = path.LastIndexOf('.');
            return (bytes, dot < 0 ? string.Empty : path[dot..].ToLowerInvariant());
        }
        catch (Exception exception) when (exception is FileNotFoundException or WidgetException)
        {
            findings.Warning(0, IssueCodes.MusicUnreadable, $"The music \"{path}\" can't be read from the store, so the video has no music.", recommendation);
            return null;
        }
    }

    // Reads a store file within a size limit; null when it is larger.
    private static async Task<byte[]?> ReadCappedAsync(IDocumentStores stores, string store, string path, int cap, CancellationToken cancellationToken)
    {
        await using var content = await stores.OpenReadAsync(store, path, cancellationToken);
        return await BoundedRead.ReadAsync(content, cap, cancellationToken);
    }

    // The spans of the video where No music mutes the music: each such scene, start to end.
    private static List<(TimeSpan From, TimeSpan To)> Muted(IReadOnlyList<TimedScene> timed) =>
        [.. timed.Where(scene => scene.Draft.Scene.Special.NoMusic).Select(scene => (TimeSpan.FromSeconds(scene.StartSec), TimeSpan.FromSeconds(scene.StartSec + scene.DurationSec)))];
}
