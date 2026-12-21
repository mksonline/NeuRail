using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using NeuRail.Core.Runs;
using NeuRail.Core.Serialization;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.TestKit.Media;
using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Tests.Api;

/// <summary>
/// Iteration 3 demo through the real app (M13.2 plan §10, with fakes for the voice, the frames and FFmpeg): Presentation
/// writes the steering deck, Doodle Video turns it into a video with the guide's video storyboard (intro, slide 5 skipped,
/// a scene after slide 8), captions and a render plan, and Save to Store puts them in the store (DEC-099); a rerun reuses every clip and segment; a draft samples scenes with
/// cards; a plan preview saves nothing.
/// </summary>
public sealed class DoodleDemoApiTests : IAsyncLifetime
{
    private const string VideoStoryboard = """
        VIDEO
        Length: about 4 minutes
        Intro: A 10-second hook – "What if every order reached the ERP in seconds?"
        Outro: Thank-you card with the logo

        SLIDE 3
        SHOW: The bars grow one by one, then a big arrow points at Q3.
        SPECIAL: Slow down

        SLIDE 5
        SPECIAL: Skip in video

        SCENE after SLIDE 8 – Why it matters
        SAY: For customers, this means faster delivery and fewer mistakes.
        SHOW: A happy customer holding a parcel, a clock showing "2 days".
        """;

    private readonly FakeSpeechEngines _voices = new();
    private readonly FakeVideoEncoder _encoder = new();
    private readonly FakeFrameRenderer _renderer = new();
    private readonly NeuRailAppFactory _factory;
    private HttpClient _client = null!;

    public DoodleDemoApiTests() => _factory = new NeuRailAppFactory
    {
        ImportBytes = 64 * 1024,
        MediaTools = true,
        ExtraServices = services => services
            .AddScoped<ISpeechEngines>(_ => _voices)
            .AddSingleton<IVideoEncoder>(_encoder)
            .AddSingleton<IFrameRenderer>(_renderer),
    };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Decks => Path.Join(_factory.DocumentsDirectory, "Steering", "Decks");

    public async ValueTask InitializeAsync()
    {
        _client = await _factory.SignedInClientAsync("ada@neurail.test");
        var folder = Path.Join(_factory.DocumentsDirectory, "Steering", "Q3");
        Directory.CreateDirectory(folder);
        Directory.CreateDirectory(Decks);
        foreach (var (name, bytes) in SteeringFixture.Files())
        {
            await File.WriteAllBytesAsync(Path.Join(folder, name), bytes, Ct);
        }

        await File.WriteAllTextAsync(Path.Join(folder, "video-storyboard.txt"), VideoStoryboard, Ct);
        var response = await _client.PostAsJsonAsync("api/v1/document-stores", new DocumentStoreInputDto("Steering", null, DocumentStoreKind.Local, "Documents", "Steering", true, true, [".txt", ".xlsx", ".pptx", ".pdf", ".png", ".jpg", ".mp4", ".srt", ".json"]), Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task Run_SteeringDeckWithVideoStoryboard_SavesTheVideoCaptionsAndPlanThenReusesEverything()
    {
        var projectId = await NeuRailAppFactory.CreateProjectAsync(_client, "Steering video");
        var started = TimeProvider.System.GetTimestamp();

        var events = await RunAsync(projectId, RunMode.Final);
        var cold = TimeProvider.System.GetElapsedTime(started);

        Assert.Empty(events.OfType<WidgetFailed>());
        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
        Assert.DoesNotContain(events.OfType<IssueRaised>(), raised => raised.Issue.Severity == IssueSeverity.Error);
        var summary = Assert.Single(events.OfType<ResultPublished>(), published => published.WidgetId == "video");
        Assert.StartsWith("steering-q3.doodle.mp4, steering-q3.doodle.srt, steering-q3.doodle.plan.json (12 scenes", summary.Title, StringComparison.Ordinal);
        Assert.Equal("Decks/steering-q3.doodle.mp4, Decks/steering-q3.doodle.srt, Decks/steering-q3.doodle.plan.json", Assert.Single(events.OfType<ResultPublished>(), published => published.WidgetId == "save-video").Title);
        Assert.Equal(12, _encoder.Segments.Count); // 10 slides, slide 5 skipped, plus the intro, the extra scene and the outro
        Assert.Contains("--> ", await File.ReadAllTextAsync(Path.Join(Decks, "steering-q3.doodle.srt"), Ct), StringComparison.Ordinal);
        Assert.StartsWith("segment:1|segment:2|", await File.ReadAllTextAsync(Path.Join(Decks, "steering-q3.doodle.mp4"), Ct), StringComparison.Ordinal);
        using (var plan = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Join(Decks, "steering-q3.doodle.plan.json"), Ct)))
        {
            Assert.Equal("final", plan.RootElement.GetProperty("quality").GetString());
            Assert.Equal(12, plan.RootElement.GetProperty("scenes").GetArrayLength());
        }

        var voiced = ((FakeSpeechEngine)_voices.Local!).Requests.Count;
        started = TimeProvider.System.GetTimestamp();
        // Reuse on: the widgets save to a store, so their steps always run, and they find what they kept.
        // (Before DEC-107 this rerun had reuse off and still reused it: the defect the review named.)
        var rerun = await RunAsync(projectId, RunMode.Final);
        var warm = TimeProvider.System.GetElapsedTime(started);

        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(rerun[^1]).Status);
        Assert.Equal(voiced, ((FakeSpeechEngine)_voices.Local!).Requests.Count);
        Assert.Equal(12, _encoder.Segments.Count);
        // With reuse on the whole video step is reused (nothing it reads changed), so it voices and encodes nothing.
        Assert.True(Assert.Single(rerun.OfType<WidgetSucceeded>(), step => step.WidgetId == "video").FromCache);
        TestContext.Current.SendDiagnosticMessage($"Doodle Video demo (fakes): cold {cold.TotalMilliseconds:F0} ms, warm {warm.TotalMilliseconds:F0} ms, {voiced} beats voiced");

        // Reuse off rebuilds what the steps keep (R4.8, DEC-107): every beat is voiced and every scene encoded again.
        var rebuilt = await RunAsync(projectId, RunMode.Final, useCache: false);

        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(rebuilt[^1]).Status);
        Assert.Equal(voiced * 2, ((FakeSpeechEngine)_voices.Local!).Requests.Count);
        Assert.Equal(24, _encoder.Segments.Count);
        Assert.DoesNotContain(rebuilt.OfType<TraceRaised>(), raised => raised.Entry.Message.StartsWith("Voice (fake): 0 characters sent", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Run_DraftAndPlanPreview_SampleWithCardsOrSaveNothing()
    {
        var projectId = await NeuRailAppFactory.CreateProjectAsync(_client, "Steering video");
        await RunAsync(projectId, RunMode.Final, deckOnly: true);
        var before = Directory.GetFiles(Decks).Length;

        var preview = await RunAsync(projectId, RunMode.PlanPreview);
        var afterPreview = Directory.GetFiles(Decks).Length;
        var draft = await RunAsync(projectId, RunMode.Draft);

        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(preview[^1]).Status);
        Assert.Equal(before, afterPreview);
        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(draft[^1]).Status);
        Assert.True(File.Exists(Path.Join(Decks, "steering-q3.doodle.draft.mp4")));
        Assert.Contains(_renderer.Scenes, scene => scene.Scene.Card is not null && scene.Style.Badge == "DRAFT");
        Assert.All(_encoder.Segments, segment => Assert.True(segment.Request.Draft));
    }

    private async Task<List<RunEvent>> RunAsync(Guid projectId, RunMode mode, bool useCache = true, bool deckOnly = false)
    {
        var video = deckOnly ? string.Empty : """
            ,{ "id": "video", "type": "flowchemy.doodle-video", "version": 2, "position": { "x": 300, "y": 0 }, "properties": {
                "voice": "Female", "store": "$store:Steering", "videoStoryboard": "Q3/video-storyboard.txt" } }
            ,{ "id": "save-video", "type": "flowchemy.save-to-store", "version": 1, "position": { "x": 600, "y": 0 }, "properties": {
                "store": "$store:Steering", "path": "Decks" } }
            """;
        var links = deckOnly ? string.Empty : """
            ,{ "from": "deck.deck", "to": "video.deck" }
            ,{ "from": "video.video", "to": "save-video.files" }
            ,{ "from": "video.captionsFile", "to": "save-video.files" }
            ,{ "from": "video.renderPlan", "to": "save-video.files" }
            """;
        var workflow = ProjectSerializer.Read($$"""
            {
              "format": "flowchemy.project",
              "formatVersion": 1,
              "name": "Demo",
              "workflows": [ { "id": "main", "name": "Main", "widgets": [
                { "id": "deck", "type": "flowchemy.presentation", "version": 2, "position": { "x": 0, "y": 0 }, "properties": {
                    "store": "$store:Steering", "folder": "Q3", "storyboard": "storyboard.txt", "fileName": "steering-q3" } },
                { "id": "save-deck", "type": "flowchemy.save-to-store", "version": 1, "position": { "x": 0, "y": 200 }, "properties": {
                    "store": "$store:Steering", "path": "Decks" } }
                {{video}}
              ], "links": [ { "from": "deck.deckFile", "to": "save-deck.files" }, { "from": "deck.handoutFile", "to": "save-deck.files" } {{links}} ] } ]
            }
            """).Project!.Workflows[0];
        var response = await _client.PostAsJsonAsync($"api/v1/projects/{projectId}/workflows/main/runs", new RunRequestDto(workflow, UseCache: useCache) { Mode = mode }, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(Ct));
        var events = new List<RunEvent>();
        await foreach (var data in ServerSentEvents.ReadAsync(reader, Ct))
        {
            events.Add(JsonSerializer.Deserialize<RunEvent>(data, JsonSerializerOptions.Web)!);
        }

        return events;
    }
}
