using System.Text;
using NeuRail.Core.Artifacts;
using NeuRail.Core.Data;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Runs;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.TestKit;
using NeuRail.TestKit.Media;
using NeuRail.Widgets.Media;
using NeuRail.Widgets.Media.Doodle;
using NeuRail.Widgets.Media.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Tests.Media;

/// <summary>
/// Doodle Video, M13.2a (R3.12–R3.16): the plan from a deck package, a voice clip per beat kept as artifacts, timing
/// from the clips, captions and the render plan saved beside the video's name, Preview plan, drafts, and the voice rules
/// (FCH8304, FCH8311, FCH8315).
/// </summary>
public sealed class DoodleVideoWidgetTests
{
    private const string VideoStoryboard = """
        VIDEO
        Length: about 4 minutes
        Intro: A 10-second hook – "What if every order reached the ERP in seconds?"
        Outro: Thank-you card with the logo

        SLIDE 1
        SPECIAL: Say it like this: Q3 = queue three

        SLIDE 5
        SPECIAL: Skip in video
        """;

    private readonly FakeDocumentStores _stores = new();
    private readonly MemoryArtifactStore _artifacts = new();
    private readonly FakeSpeechEngines _engines = new();
    private readonly FakeVideoEncoder _encoder = new();
    private readonly FakeFrameRenderer _renderer = new();

    public DoodleVideoWidgetTests() => _stores.Files["Decks/steering-q3.pptx"] = "pptx";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private FakeSpeechEngine Local => (FakeSpeechEngine)_engines.Local!;

    [Fact]
    public async Task Execute_Final_SaysEachBeatOnceAndKeepsTheVideoCaptionsAndPlan()
    {
        var harness = await HarnessAsync();

        await harness.RunAsync(Token);

        Assert.Equal(8, Local.Requests.Count);
        Assert.All(Local.Requests, request => Assert.Equal(("f-en", "en-CA", 1.0), (request.VoiceId, request.Language, request.Rate)));
        var (video, captions, renderPlan) = (harness.Output(w => w.Video)!, harness.Output(w => w.CaptionsFile)!, harness.Output(w => w.RenderPlan)!);
        Assert.Equal(("steering-q3.doodle.mp4", "steering-q3.doodle.srt", "steering-q3.doodle.plan.json"), (video.Name, captions.Name, renderPlan.Name));
        Assert.All([video, captions, renderPlan], file => Assert.Equal(("steering-q3.doodle", ArtifactFolder.Files), (file.Family, file.Artifact.Folder)));
        Assert.Equal("segment:1|segment:2|segment:3|segment:4|segment:5", _artifacts.Text(video));
        Assert.All(_encoder.Segments, segment => Assert.Equal((VideoFormat.Final, false), (segment.Request.Format, segment.Request.Draft)));
        Assert.Equal(_encoder.Segments.Select(segment => (int)Math.Round(segment.Request.Duration.TotalSeconds * 30)), _encoder.Segments.Select(segment => segment.Frames));
        Assert.StartsWith("1\n", Assert.Single(_encoder.Joins).CaptionsSrt, StringComparison.Ordinal);
        Assert.All(_renderer.Scenes, scene => Assert.Equal((true, (string?)null, "Calibri"), (scene.Style.Hand, scene.Style.Badge, scene.Style.Font)));
        Assert.Equal(["title", "point1"], _renderer.Scenes[1].Scene.Reveals.Select(reveal => reveal.Element).Take(2));
        var srt = FileText(".srt");
        Assert.StartsWith("1\n00:00:00,000 --> ", srt, StringComparison.Ordinal);
        Assert.Contains("twelve percent", srt, StringComparison.Ordinal);
        var plan = RenderPlan.Read(FileText(".plan.json"));
        Assert.Equal(("final", 5, "fake", "estimated", "female"), (plan.Quality, plan.Scenes.Count, plan.Voice!.Engine, plan.Voice.Timings, plan.Voice.Gender));
        Assert.Equal(["audio/s01-b1.wav"], plan.Scenes[0].Beats.Select(beat => beat.Audio));
        Assert.Equal("segments/scene-01.mp4", plan.Scenes[0].Segment);
        Assert.Equal(["twelve percent"], plan.Scenes[2].Beats[1].Emphasis);
        Assert.Equal((1920, 30, true), (plan.Output!.Width, plan.Output.Fps, plan.Output.Captions));
        var clips = _artifacts.Puts.Where(draft => draft.Kind == VoiceStage.Kind).ToList();
        Assert.Equal(8, clips.Count);
        Assert.All(clips, clip => Assert.Equal((ArtifactFolder.Renders, "audio/wav"), (clip.Folder, clip.MediaType)));
        Assert.Equal("scene-02-b1", clips[1].Subject);
        Assert.Contains(_artifacts.Puts, draft => draft.Kind == "scene-strip" && draft.MediaType == "image/svg+xml");
        Assert.Contains(_artifacts.Puts, draft => draft.Kind == "captions");
        Assert.Contains(harness.Context.Reported, issue => issue.Code == IssueCodes.TimingsEstimated);
        Assert.StartsWith("# Doodle video plan: 5 scenes", (string)Assert.Single(harness.Published).Value!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_Rerun_ReusesEveryClip()
    {
        var first = await HarnessAsync();
        await first.RunAsync(Token);
        var second = await HarnessAsync();

        await second.RunAsync(Token);

        var sent = Local.Requests.Sum(request => request.Text.Length);
        Assert.Contains(first.Traces, trace => trace.Message == $"Voice (fake): {sent} characters sent for 8 beats, 0 beats reused. Rendered 5 of 5 segments; the rest were reused.");
        Assert.Contains(second.Traces, trace => trace.Message == "Voice (fake): 0 characters sent for 0 beats, 8 beats reused. Rendered 0 of 5 segments; the rest were reused.");
        Assert.Equal(8, Local.Requests.Count);
        Assert.Equal(5, _encoder.Segments.Count);
        Assert.Equal(2, _encoder.Joins.Count);
        Assert.Equal((first.Output(w => w.Video)!.Name, first.Output(w => w.Video)!.Artifact.Hash), (second.Output(w => w.Video)!.Name, second.Output(w => w.Video)!.Artifact.Hash));
    }

    [Fact]
    public async Task Execute_PlanPreview_ShowsTheStripAndScriptWithoutVoiceOrAFile()
    {
        var harness = await HarnessAsync();
        harness.Context.Run = harness.Context.Run with { Mode = RunMode.PlanPreview };

        await harness.RunAsync(Token);

        Assert.Empty(_engines.Asked);
        Assert.Empty(_artifacts.Files);
        Assert.Equal("Plan preview (5 scenes): no file made", Assert.Single(harness.Published).Title);
        Assert.Contains("estimated at 150 words a minute", (string)harness.Published[0].Value!, StringComparison.Ordinal);
        Assert.False(harness.Context.TryGetOutput(harness.Widget.RenderPlan, out _));
        var plan = RenderPlan.Read(Encoding.UTF8.GetString(_artifacts.Puts.Single(draft => draft.Kind == "render-plan").Content.Span));
        Assert.Equal(("plan", null), (plan.Quality, plan.Scenes[0].Beats[0].Audio));
    }

    [Fact]
    public async Task Execute_Draft_SamplesScenesWithTheLocalVoiceAndKeepsDraftFiles()
    {
        var hosted = new FakeSpeechEngine("Hosted", isLocal: false);
        _engines.Hosted = hosted;
        var harness = await HarnessAsync(w => w.VoiceSource = new CredentialRef("Hosted"));
        harness.Context.Run = harness.Context.Run with { Mode = RunMode.Draft, Sample = SampleOptions.Default };

        await harness.RunAsync(Token);

        Assert.Empty(hosted.Requests);
        Assert.NotEmpty(Local.Requests);
        var plan = RenderPlan.Read(FileText(".plan.json"));
        Assert.Equal("draft-540p15", plan.Quality);
        Assert.InRange(plan.Scenes.Count, 1, 4);
        Assert.Equal((960, 15), (plan.Output!.Width, plan.Output.Fps));
        Assert.All(_artifacts.Files, file => Assert.Equal("draft", file.Qualifier));
        Assert.Equal(5, _encoder.Segments.Count);
        Assert.All(_encoder.Segments, segment => Assert.True(segment.Request.Draft));
        var cards = _renderer.Scenes.Where(scene => scene.Scene.Card is not null).ToList();
        Assert.Equal(5 - plan.Scenes.Count, cards.Count);
        Assert.All(cards, card => Assert.EndsWith("not in this draft", card.Scene.Card, StringComparison.Ordinal));
        Assert.All(_renderer.Scenes, scene => Assert.Equal(("DRAFT", true, false), (scene.Style.Badge, scene.Style.Simplified, scene.Style.Hand)));
        Assert.Equal(plan.DurationSec ?? 0, plan.Scenes.Sum(scene => scene.DurationSec ?? 0) + (cards.Count * RenderStage.CardSec), 3);
    }

    [Fact]
    public async Task Execute_DraftWithoutALocalVoice_UsesTheChosenSourceAndSaysSo()
    {
        var hosted = new FakeSpeechEngine("Hosted", isLocal: false);
        _engines.Hosted = hosted;
        _engines.Local = null;
        var harness = await HarnessAsync(w => w.VoiceSource = new CredentialRef("Hosted"));
        harness.Context.Run = harness.Context.Run with { Mode = RunMode.Draft, Sample = new SampleOptions(100, SampleStrategy.Smart) };

        await harness.RunAsync(Token);

        Assert.Equal(8, hosted.Requests.Count);
        Assert.Contains(harness.Traces, trace => trace.Message.Contains("chosen voice source", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Execute_ConfidentialDeckWithAHostedVoice_StopsBeforeAnyCall(bool byLabel)
    {
        var hosted = new FakeSpeechEngine("Hosted", isLocal: false);
        _engines.Hosted = hosted;
        var harness = await HarnessAsync(
            w =>
            {
                w.VoiceSource = new CredentialRef("Hosted");
                w.Floor = byLabel ? Sensitivity.Public : Sensitivity.Confidential;
            },
            byLabel ? Sensitivity.Confidential : null);

        var error = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains("can't go to the hosted voice", error.Message, StringComparison.Ordinal);
        Assert.Contains(harness.Context.Reported, issue => issue.Code == IssueCodes.HostedVoiceConfidential);
        Assert.Empty(hosted.Requests);
        Assert.Empty(_artifacts.Files);
    }

    [Fact]
    public async Task Execute_NoVoiceEngine_IsFch8315()
    {
        _engines.Local = null;
        var harness = await HarnessAsync();

        await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Equal(IssueCodes.NoVoiceEngine, Assert.Single(harness.Context.Reported, issue => issue.Severity == IssueSeverity.Error).Code);
    }

    [Fact]
    public async Task Execute_NoVoiceOfTheGender_UsesAnotherWithAWarning()
    {
        Local.Voices.RemoveAll(voice => voice.Gender == VoiceGender.Male);
        var harness = await HarnessAsync(w => w.Voice = VoiceGender.Male);

        await harness.RunAsync(Token);

        Assert.All(Local.Requests, request => Assert.Equal("f-en", request.VoiceId));
        Assert.Contains("no male voice", Assert.Single(harness.Context.Reported, issue => issue.Code == IssueCodes.VoiceUnsuited).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, IssueSeverity.Warning)]
    [InlineData(true, IssueSeverity.Error)]
    public async Task Execute_LanguageTheEngineLacks_WarnsOrStopsWhenConfidential(bool confidential, IssueSeverity severity)
    {
        Local.Voices.Clear();
        Local.Voices.Add(new SpeechVoice("fr", "Amélie", VoiceGender.Female, "fr-FR", true));
        var harness = await HarnessAsync(w => w.Floor = confidential ? Sensitivity.Confidential : Sensitivity.Public);

        var run = harness.RunAsync(Token);
        if (confidential)
        {
            await Assert.ThrowsAsync<WidgetException>(() => run);
        }
        else
        {
            await run;
        }

        Assert.Equal(severity, Assert.Single(harness.Context.Reported, issue => issue.Code == IssueCodes.VoiceUnsuited).Severity);
    }

    [Fact]
    public async Task Execute_EngineWithoutVoices_IsAnError()
    {
        Local.Voices.Clear();
        var harness = await HarnessAsync();

        await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains(harness.Context.Reported, issue => issue.Code == IssueCodes.VoiceUnsuited && issue.Severity == IssueSeverity.Error);
    }

    [Fact]
    public async Task Execute_VideoStoryboardFromAConfidentialStore_StopsTheHostedVoice()
    {
        _stores.Files["Decks/video.txt"] = VideoStoryboard;
        _stores.Label = Sensitivity.Confidential;
        var hosted = new FakeSpeechEngine("Hosted", isLocal: false);
        _engines.Hosted = hosted;
        var harness = await HarnessAsync(
            w =>
            {
                w.VoiceSource = new CredentialRef("Hosted");
                w.VideoStoryboard = "Decks/video.txt";
            },
            Sensitivity.Public);

        await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains(harness.Context.Reported, issue => issue.Code == IssueCodes.HostedVoiceConfidential);
        Assert.Empty(hosted.Requests);
    }

    [Fact]
    public async Task Execute_ConfidentialStep_LabelsTheVideosFiles()
    {
        var harness = await HarnessAsync(sensitivity: Sensitivity.Public);
        harness.Context.Sensitivity = Sensitivity.Confidential;

        await harness.RunAsync(Token);

        Assert.NotEmpty(_artifacts.Files);
        Assert.All(_artifacts.Files, file => Assert.Equal(Sensitivity.Confidential, file.Sensitivity));
    }

    [Fact]
    public async Task Execute_VideoStoryboardFile_AddsBookendsSkipsRespellsAndItsLengthWins()
    {
        _stores.Files["Decks/video.txt"] = VideoStoryboard;
        var harness = await HarnessAsync(w =>
        {
            w.VideoStoryboard = "Decks/video.txt";
            w.TargetMinutes = 1;
        });

        await harness.RunAsync(Token);

        var plan = RenderPlan.Read(FileText(".plan.json"));
        Assert.Equal(["scene-intro", "scene-01", "scene-02", "scene-03", "scene-04", "scene-outro"], plan.Scenes.Select(scene => scene.Id));
        Assert.Equal(TimingPlanner.MinRate, plan.Voice!.Rate); // the storyboard's 4 minutes win over the property's 1
        Assert.Contains(Local.Requests, request => request.Text == "Welcome to the queue three update.");
        Assert.Contains("Q3 update", FileText(".srt"), StringComparison.Ordinal);
        Assert.Contains(harness.Context.Reported, issue => issue.Code == IssueCodes.LengthFromStoryboard);
        Assert.Contains(harness.Context.Reported, issue => issue.Code == IssueCodes.LengthMissed);
    }

    [Fact]
    public async Task Execute_VideoStoryboardDocx_IsReadThroughTheFileReader()
    {
        _stores.Files["Decks/video.docx"] = "docx";
        var reader = new FakeReader();
        var harness = await HarnessAsync(w => w.VideoStoryboard = "Decks/video.docx", services: s => s.AddSingleton<IStoryboardFileReader>(reader));

        await harness.RunAsync(Token);

        Assert.Contains(Local.Requests, request => request.Text.StartsWith("What if every order", StringComparison.Ordinal));
        Assert.Equal("video.docx", reader.FileName);
    }

    [Fact]
    public async Task Execute_NoOutputLinked_StillReadsTheLinkedVideoStoryboardText()
    {
        // Regression (M13.4): the input was checked with IsLinked, which answers for outputs only, so with no output
        // linked the linked storyboard text was ignored.
        var harness = (await HarnessAsync()).WithInput(w => w.VideoStoryboardText, VideoStoryboard);
        harness.Context.LinkedOutputs = new HashSet<string>();

        await harness.RunAsync(Token);

        var plan = RenderPlan.Read(FileText(".plan.json"));
        Assert.Equal("scene-intro", plan.Scenes[0].Id);
    }

    [Fact]
    public async Task Execute_BothStoryboardSources_IsFch8003()
    {
        var harness = (await HarnessAsync(w => w.VideoStoryboard = "Decks/video.txt")).WithInput(w => w.VideoStoryboardText, VideoStoryboard);

        await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Equal(IssueCodes.StoryboardMissing, Assert.Single(harness.Context.Reported).Code);
    }

    [Fact]
    public async Task Execute_PresentationStoryboard_IsRefused()
    {
        var harness = (await HarnessAsync()).WithInput(w => w.VideoStoryboardText, "PRESENTATION\nTitle: x\n");

        await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains(harness.Context.Reported, issue => issue.Code == IssueCodes.StoryboardSyntax);
        Assert.Empty(Local.Requests);
    }

    [Fact]
    public async Task Execute_StoryboardMissingOrTooLarge_Fails()
    {
        _stores.AddBytes("big.txt", new byte[DoodleVideoWidget.MaxStoryboardBytes + 1]);

        var missing = await HarnessAsync(w => w.VideoStoryboard = "nope.txt", services: s => s.AddSingleton<IDocumentStores>(new MissingFileStores(_stores)));
        var big = await HarnessAsync(w => w.VideoStoryboard = "big.txt");

        Assert.Contains("no video storyboard", (await Assert.ThrowsAsync<WidgetException>(() => missing.RunAsync(Token))).Message, StringComparison.Ordinal);
        Assert.Contains("larger than 20 MB", (await Assert.ThrowsAsync<WidgetException>(() => big.RunAsync(Token))).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_RerunUnderAHigherLabel_ReusesNothing()
    {
        await (await HarnessAsync(sensitivity: Sensitivity.Internal)).RunAsync(Token);

        await (await HarnessAsync(sensitivity: Sensitivity.Confidential)).RunAsync(Token);

        Assert.Equal(16, Local.Requests.Count);
        Assert.Equal(10, _encoder.Segments.Count);
        Assert.All(_artifacts.Puts.Where(put => put.Kind is VoiceStage.Kind or RenderStage.Kind).Skip(13), put => Assert.Equal(Sensitivity.Confidential, put.Sensitivity));
    }

    [Fact]
    public async Task Execute_PackageNotKeptWithAHostedVoice_FailsClosed()
    {
        var hosted = new FakeSpeechEngine("Hosted", isLocal: false);
        _engines.Hosted = hosted;
        var harness = await HarnessAsync(w => w.VoiceSource = new CredentialRef("Hosted"), pieces: false);

        await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains(harness.Context.Reported, issue => issue.Code == IssueCodes.HostedVoiceConfidential);
        Assert.Contains(harness.Traces, trace => trace.Message.StartsWith("The deck package wasn't kept", StringComparison.Ordinal));
        Assert.Empty(hosted.Requests);
    }

    [Fact]
    public async Task Execute_FinalWithMusic_MixesItUnderTheVoiceAndMutesNoMusicScenes()
    {
        _stores.AddBytes("Music/calm.MP3", [1, 2, 3]);
        var harness = (await HarnessAsync(w => w.Music = "Music/calm.MP3")).WithInput(w => w.VideoStoryboardText, "VIDEO\n\nSLIDE 2\nSPECIAL: No music\n");

        await harness.RunAsync(Token);

        var join = Assert.Single(_encoder.Joins);
        var music = join.Music!;
        Assert.Equal((".mp3", DoodleVideoWidget.MusicDuckDb), (music.Extension, music.DuckDb));
        Assert.Equal([1, 2, 3], music.Content.ToArray());
        var plan = RenderPlan.Read(FileText(".plan.json"));
        var muted = Assert.Single(music.Muted);
        var scene = plan.Scenes.Single(scene => Math.Abs((scene.StartSec ?? 0) - muted.From.TotalSeconds) < 0.001);
        Assert.Equal(scene.DurationSec ?? 0, (muted.To - muted.From).TotalSeconds, 3);
        Assert.Equal(plan.DurationSec ?? 0, join.Duration.TotalSeconds, 3);
        Assert.Equal("Music/calm.MP3", plan.Music!.File);
    }

    [Fact]
    public async Task Execute_DraftWithMusic_LeavesItOut()
    {
        _stores.AddBytes("Music/calm.mp3", [1]);
        var harness = await HarnessAsync(w => w.Music = "Music/calm.mp3");
        harness.Context.Run = harness.Context.Run with { Mode = RunMode.Draft };

        await harness.RunAsync(Token);

        Assert.Null(Assert.Single(_encoder.Joins).Music);
    }

    [Fact]
    public async Task Execute_MusicMissingTooLargeOrRefused_KeepsTheVideoWithoutIt()
    {
        _stores.AddBytes("big.mp3", new byte[DoodleVideoWidget.MaxMusicBytes + 1]);
        _stores.AddBytes("odd.wav", [9]);
        var missing = await HarnessAsync(w => w.Music = "gone.mp3", services: s => s.AddSingleton<IDocumentStores>(new MissingFileStores(_stores)));
        await missing.RunAsync(Token);
        var big = await HarnessAsync(w => w.Music = "big.mp3");
        await big.RunAsync(Token);
        _encoder.RefuseMusic = true;
        var refused = await HarnessAsync(w => w.Music = "odd.wav");
        await refused.RunAsync(Token);

        Assert.Contains(missing.Context.Reported, issue => issue.Code == IssueCodes.MusicUnreadable && issue.Message.Contains("can't be read", StringComparison.Ordinal));
        Assert.Contains(big.Context.Reported, issue => issue.Code == IssueCodes.MusicUnreadable && issue.Message.Contains("larger than 50 MB", StringComparison.Ordinal));
        Assert.Contains(refused.Context.Reported, issue => issue.Code == IssueCodes.MusicUnreadable && issue.Message.Contains("FFmpeg", StringComparison.Ordinal));
        Assert.Equal([null, null, ".wav", null], _encoder.Joins.Select(join => join.Music?.Extension));
        Assert.Equal("steering-q3.doodle.mp4", refused.Output(w => w.Video)!.Name);
    }

    [Fact]
    public async Task Execute_EngineTimingsAndCaptionsOff_KeepsTheVideoAndPlanOnly()
    {
        Local.GivesTimings = true;
        var harness = await HarnessAsync(w =>
        {
            w.Captions = false;
            w.FileName = "Decks/video";
        });

        await harness.RunAsync(Token);

        Assert.False(harness.Context.TryGetOutput(harness.Widget.CaptionsFile, out _));
        Assert.Equal(["video.mp4", "video.plan.json"], _artifacts.Files.Select(FileLink.NameOf));
        Assert.Null(Assert.Single(_encoder.Joins).CaptionsSrt);
        Assert.DoesNotContain(harness.Context.Reported, issue => issue.Code == IssueCodes.TimingsEstimated);
        Assert.Equal("engine", RenderPlan.Read(FileText(".plan.json")).Voice!.Timings);
    }

    [Theory]
    [InlineData("#FFFF00", true)]
    [InlineData("#123456", false)]
    [InlineData("red", false)]
    public async Task Execute_LightAccent_IsDarkenedAsADecision(string accent, bool darkened)
    {
        var harness = await HarnessAsync(manifest: DoodleDeck.Manifest(accent));
        harness.Context.Run = harness.Context.Run with { Mode = RunMode.PlanPreview };

        await harness.RunAsync(Token);

        Assert.Equal(darkened, _artifacts.Puts.Any(draft => draft.Subject == "video.accent"));
    }

    [Fact]
    public async Task Execute_NoDeck_Fails()
    {
        var harness = new WidgetTestHarness<DoodleVideoWidget>(configureServices: s => s.AddSingleton<IDocumentStores>(_stores));

        Assert.Contains("\"Deck\" has no value", (await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token))).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_BeatTooLong_Fails()
    {
        var long_ = string.Join(' ', Enumerable.Repeat("word", 900));
        var manifest = DoodleDeck.Manifest() with { Slides = [DoodleDeck.Slide(1, "Long", [], new DeckNotes([new DeckBeat("title", long_, long_)], true))] };
        var harness = await HarnessAsync(manifest: manifest);

        Assert.Contains("longer than 4000", (await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token))).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, "libx264", true, IssueCodes.FfmpegMissing)]
    [InlineData(true, null, true, IssueCodes.EncoderMissing)]
    [InlineData(true, "libx264", false, IssueCodes.EncoderMissing)]
    public async Task Execute_FfmpegMissingOrIncomplete_StopsBeforeAnyVoice(bool found, string? video, bool aac, string code)
    {
        _encoder.Status = new VideoEncoderStatus(found, video, aac);
        var harness = await HarnessAsync();

        await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Equal(code, Assert.Single(harness.Context.Reported, issue => issue.Severity == IssueSeverity.Error).Code);
        Assert.Empty(Local.Requests);
        Assert.Empty(_artifacts.Files);
    }

    [Fact]
    public async Task Execute_FfmpegMissing_StillPreviewsThePlan()
    {
        _encoder.Status = new VideoEncoderStatus(false, null, false);
        var harness = await HarnessAsync();
        harness.Context.Run = harness.Context.Run with { Mode = RunMode.PlanPreview };

        await harness.RunAsync(Token);

        Assert.DoesNotContain(harness.Context.Reported, issue => issue.Code == IssueCodes.FfmpegMissing);
    }

    [Fact]
    public async Task Execute_NoFontOrAnotherFont_IsAnErrorOrATrace()
    {
        _renderer.Font = null;
        var missing = await HarnessAsync();
        await Assert.ThrowsAsync<WidgetException>(() => missing.RunAsync(Token));
        _renderer.Font = "Arial";

        var other = await HarnessAsync();
        await other.RunAsync(Token);

        Assert.Contains(missing.Context.Reported, issue => issue.Code == IssueCodes.FontMissing);
        Assert.Contains(other.Traces, trace => trace.Message == "Lettered with Arial: the deck's font Calibri isn't installed on this server.");
    }

    [Fact]
    public async Task Execute_OneSlideChanged_RendersOnlyItsScene()
    {
        await (await HarnessAsync()).RunAsync(Token);
        var manifest = DoodleDeck.Manifest();
        var changed = manifest with { Slides = [.. manifest.Slides.Select(slide => slide.Number == 2 ? slide with { Title = "Where we are now", Elements = [.. slide.Elements.Select(element => element.Id == "title" ? element with { Text = "Where we are now" } : element)] } : slide)] };

        await (await HarnessAsync(manifest: changed)).RunAsync(Token);

        Assert.Equal(6, _encoder.Segments.Count);
        Assert.Equal("Where we are now", _renderer.Scenes[^1].Scene.Elements[0].Lines[0]);
        Assert.Equal(8, Local.Requests.Count);
    }

    [Fact]
    public void Family_FileNameOrDeck_GivesTheName()
    {
        var deck = new DeckPackage("S", "Decks/q3.pptx", "q3", DoodleDeck.Manifest());
        var linked = deck with { DeckPath = string.Empty, File = new FileLink("steering.pptx", new ArtifactRef("1", "n", "h", ArtifactFolder.Files, "steering", "deck", "x", 1)) };

        Assert.Equal("v", new DoodleVideoWidget { FileName = "Out/v.mp4" }.Family(deck));
        Assert.Equal("v", new DoodleVideoWidget { FileName = "\\Out\\v" }.Family(deck));
        Assert.Equal("q3.doodle", new DoodleVideoWidget().Family(deck));
        Assert.Equal("steering.doodle", new DoodleVideoWidget().Family(linked));
        Assert.Equal("q3.doodle", new DoodleVideoWidget().Family(deck with { DeckPath = string.Empty }));
    }

    [Fact]
    public void Respell_Words_ReplacesWholeWordsOnly() =>
        Assert.Equal(
            "The S-A-P plan, not SAPPHIRE; dollar one S-A-P.",
            VoiceStage.Respell("The SAP plan, not SAPPHIRE; $1 sap.", [new Pronunciation("sap", "S-A-P"), new Pronunciation(string.Empty, "x"), new Pronunciation("$1", "dollar one")]));

    [Fact]
    public void Validate_BadSettings_NamesEachProperty()
    {
        var issues = WidgetValidator.Validate(new DoodleVideoWidget { Store = "Steering", VideoStoryboard = "v.pdf", Music = "m.ogg", TargetMinutes = 90, FileName = "v.mp3" }).ToList();

        Assert.Equal(["videoStoryboard", "music", "targetMinutes", "store", "fileName"], issues.Select(issue => issue.Path));
        Assert.Empty(WidgetValidator.Validate(new DoodleVideoWidget { Store = "$store:Steering", VideoStoryboard = "v.docx", Music = "m.mp3", TargetMinutes = 4, FileName = "v.mp4" }));
    }

    [Fact]
    public void Descriptor_DeclaresItsRequirementsAndDraftProfile()
    {
        var descriptor = WidgetDescriptor.Create<DoodleVideoWidget>();

        Assert.Equal((DoodleVideoWidget.TypeId, "Shape"), (descriptor.TypeId, descriptor.Category));
        Assert.Equal([("ffmpeg", false), ("local-voice", true)], descriptor.Requirements.Select(requirement => (requirement.Component, requirement.Optional)));
        Assert.NotNull(descriptor.DraftProfile);
        Assert.Equal(["deck", "videoStoryboardText"], descriptor.Inputs.Select(port => port.Id));
        Assert.Equal(["video", "captionsFile", "renderPlan"], descriptor.Outputs.Select(port => port.Id));
        Assert.All(descriptor.Outputs, port => Assert.Equal("file", port.DataType));
    }

    [Fact]
    public void Properties_RoundTrip() =>
        WidgetAssert.RoundTrips<DoodleVideoWidget>(w =>
        {
            w.Store = "$store:Steering";
            w.VideoStoryboard = "Decks/video.docx";
            w.Music = "Music/calm.mp3";
            w.Voice = VoiceGender.Male;
            w.VoiceSource = new CredentialRef("Speech");
            w.Captions = false;
            w.TargetMinutes = 4.5;
            w.FileName = "steering.doodle";
            w.Floor = Sensitivity.Confidential;
            w.Overrides = [new Override("scene-02.beat-1", ScenePlanner.MatchKind, OverrideAction.Choose, ArtifactHash.OfText("x")) { Value = "point2" }];
        });

    private async Task<WidgetTestHarness<DoodleVideoWidget>> HarnessAsync(
        Action<DoodleVideoWidget>? configure = null, Sensitivity? sensitivity = null, DeckManifest? manifest = null, Action<IServiceCollection>? services = null, bool pieces = true)
    {
        var deck = await DoodleDeck.KeepAsync(_artifacts, manifest, sensitivity, pieces);
        var harness = new WidgetTestHarness<DoodleVideoWidget>(
            configure,
            collection =>
            {
                collection.AddSingleton<IDocumentStores>(_stores).AddSingleton<ISpeechEngines>(_engines)
                    .AddSingleton<IVideoEncoder>(_encoder).AddSingleton<IFrameRenderer>(_renderer);
                services?.Invoke(collection);
            });
        harness.Context.Artifacts = _artifacts;
        return harness.WithInput(w => w.Deck, deck);
    }

    // The text of the last kept file whose name ends in the suffix.
    private string FileText(string suffix)
    {
        var kept = _artifacts.Files.Last(file => FileLink.NameOf(file).EndsWith(suffix, StringComparison.Ordinal));
        return _artifacts.Text(new FileLink(FileLink.NameOf(kept), kept));
    }

    private sealed class FakeReader : IStoryboardFileReader
    {
        public string? FileName { get; private set; }

        public IReadOnlyList<string> Extensions { get; } = [".docx"];

        public Task<StoryboardFile> ReadAsync(Stream content, string fileName, CancellationToken cancellationToken)
        {
            FileName = fileName;
            return Task.FromResult(new StoryboardFile(VideoStoryboard, []));
        }
    }

    // A store whose files are the given ones, except nope.txt, which isn't found.
    private sealed class MissingFileStores(FakeDocumentStores inner) : IDocumentStores
    {
        public Task<IReadOnlyList<StoreItem>> ListAsync(string store, string folder, CancellationToken cancellationToken) => inner.ListAsync(store, folder, cancellationToken);

        public Task<Stream> OpenReadAsync(string store, string path, CancellationToken cancellationToken) =>
            path is "nope.txt" or "gone.mp3" ? throw new FileNotFoundException("missing") : inner.OpenReadAsync(store, path, cancellationToken);

        public Task AddAsync(string store, string path, Stream content, CancellationToken cancellationToken) => inner.AddAsync(store, path, content, cancellationToken);
    }
}
