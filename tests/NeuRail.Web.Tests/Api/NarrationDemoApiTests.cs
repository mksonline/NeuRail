using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using NeuRail.Core.Rendering;
using NeuRail.Core.Runs;
using NeuRail.Core.Serialization;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.TestKit.Media;
using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Tests.Api;

/// <summary>
/// Iteration 3 demo steps 9–10 through the real app (M13.3 plan §10, with fakes for the voice and FFmpeg): Presentation
/// writes the steering deck and Audio Narration narrates it to an MP3 with a chapter per slide, which Save to Store puts
/// in the store (DEC-099); a rerun voices and encodes
/// nothing; a PDF report becomes a 6-minute Summary with a transcript; a script preview saves nothing; a draft samples
/// chapters.
/// </summary>
public sealed class NarrationDemoApiTests : IAsyncLifetime
{
    private static readonly string[] Topics =
    [
        "Background", "Scope", "Field visits", "Response times", "Vehicles", "Staffing", "Customer feedback", "Costs", "Risks", "Next steps",
    ];

    private readonly FakeSpeechEngines _voices = new();
    private readonly FakeAudioEncoder _encoder = new();
    private readonly NeuRailAppFactory _factory;
    private HttpClient _client = null!;

    public NarrationDemoApiTests() => _factory = new NeuRailAppFactory
    {
        ImportBytes = 64 * 1024,
        MediaTools = true,
        ExtraServices = services => services
            .AddScoped<ISpeechEngines>(_ => _voices)
            .AddSingleton<IAudioEncoder>(_encoder),
    };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Decks => Path.Join(_factory.DocumentsDirectory, "Steering", "Decks");

    private string Reports => Path.Join(_factory.DocumentsDirectory, "Steering", "Reports");

    private FakeSpeechEngine Local => (FakeSpeechEngine)_voices.Local!;

    public async ValueTask InitializeAsync()
    {
        _client = await _factory.SignedInClientAsync("ada@neurail.test");
        var folder = Path.Join(_factory.DocumentsDirectory, "Steering", "Q3");
        Directory.CreateDirectory(folder);
        Directory.CreateDirectory(Decks);
        Directory.CreateDirectory(Reports);
        foreach (var (name, bytes) in SteeringFixture.Files())
        {
            await File.WriteAllBytesAsync(Path.Join(folder, name), bytes, Ct);
        }

        var response = await _client.PostAsJsonAsync("api/v1/document-stores", new DocumentStoreInputDto("Steering", null, DocumentStoreKind.Local, "Documents", "Steering", true, true, [".txt", ".xlsx", ".pptx", ".pdf", ".png", ".jpg", ".mp3", ".md"]), Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task Run_SteeringDeckNarrated_SavesAnMp3WithAChapterPerSlideThenReusesEverything()
    {
        var projectId = await NeuRailAppFactory.CreateProjectAsync(_client, "Steering narration");

        var events = await RunAsync(projectId, RunMode.Final, Narration("""{ "voice": "Female", "mode": "Narrated", "store": "$store:Steering" }"""), linked: true);

        Assert.Empty(events.OfType<WidgetFailed>());
        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
        Assert.DoesNotContain(events.OfType<IssueRaised>(), raised => raised.Issue.Severity == IssueSeverity.Error);
        var summary = Assert.Single(events.OfType<ResultPublished>(), published => published.WidgetId == "audio");
        Assert.StartsWith("steering-q3.narration.mp3 (10 chapters, ", summary.Title, StringComparison.Ordinal);
        Assert.Equal("Decks/steering-q3.narration.mp3", Assert.Single(events.OfType<ResultPublished>(), published => published.WidgetId == "save").Title);
        Assert.Equal(10, _encoder.Requests.Count);
        var mp3 = await File.ReadAllBytesAsync(Path.Join(Decks, "steering-q3.narration.mp3"), Ct);
        Assert.Equal("ID3"u8.ToArray(), mp3[..3]);
        Assert.Equal(10, Count(Encoding.Latin1.GetString(mp3, 0, Math.Min(mp3.Length, 64 * 1024)), "CHAP"));

        var voiced = Local.Requests.Count;
        // Reuse on: the widget saves to a store, so its step always runs, and it finds its kept notes and clips.
        // (Before DEC-107 this rerun had reuse off and still reused them: the defect the review named.)
        var rerun = await RunAsync(projectId, RunMode.Final, Narration("""{ "voice": "Female", "mode": "Narrated", "store": "$store:Steering" }"""), linked: true);

        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(rerun[^1]).Status);
        Assert.Equal(voiced, Local.Requests.Count);
        Assert.Equal(10, _encoder.Requests.Count);
        Assert.Contains(rerun.OfType<TraceRaised>(), raised => raised.Entry.Message.StartsWith("Voice (fake): 0 characters sent", StringComparison.Ordinal));

        // Reuse off rebuilds what the step keeps (R4.8, DEC-107): every clip is voiced and encoded again.
        var rebuilt = await RunAsync(projectId, RunMode.Final, Narration("""{ "voice": "Female", "mode": "Narrated", "store": "$store:Steering" }"""), linked: true, useCache: false);

        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(rebuilt[^1]).Status);
        Assert.Equal(voiced * 2, Local.Requests.Count);
        Assert.Equal(20, _encoder.Requests.Count);
        Assert.DoesNotContain(rebuilt.OfType<TraceRaised>(), raised => raised.Entry.Message.StartsWith("Voice (fake): 0 characters sent", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Run_PdfReportSummary_FitsSixMinutesAndSavesTheTranscript()
    {
        await WriteReportAsync();
        var projectId = await NeuRailAppFactory.CreateProjectAsync(_client, "Report narration");

        var events = await RunAsync(projectId, RunMode.Final, Narration("""
            { "voice": "Male", "mode": "Summary", "store": "$store:Steering", "document": "Reports/field-report.pdf", "targetMinutes": 6, "transcript": true }
            """), linked: false, deck: false);

        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
        var words = Local.Requests.Sum(request => request.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length);
        Assert.InRange(words, 300, 990);
        var transcript = await File.ReadAllTextAsync(Path.Join(Reports, "field-report.narration.transcript.md"), Ct);
        Assert.StartsWith("# ", transcript, StringComparison.Ordinal);
        Assert.Contains("· 3. Field visits", transcript, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Join(Reports, "field-report.narration.mp3")));
    }

    [Fact]
    public async Task Run_ScriptPreviewAndDraft_SaveNothingOrDraftNames()
    {
        await WriteReportAsync();
        var projectId = await NeuRailAppFactory.CreateProjectAsync(_client, "Report narration");
        var widget = Narration("""{ "voice": "Female", "mode": "AsWritten", "store": "$store:Steering", "document": "Reports/field-report.pdf" }""");
        var before = Directory.GetFiles(Reports).Length;

        var preview = await RunAsync(projectId, RunMode.PlanPreview, widget, linked: false, deck: false);
        var afterPreview = Directory.GetFiles(Reports).Length;
        var previewVoiced = Local.Requests.Count;
        var draft = await RunAsync(projectId, RunMode.Draft, widget, linked: false, deck: false);

        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(preview[^1]).Status);
        Assert.Equal(before, afterPreview);
        Assert.Equal(0, previewVoiced);
        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(draft[^1]).Status);
        Assert.True(File.Exists(Path.Join(Reports, "field-report.narration.draft.mp3")));
        Assert.All(_encoder.Requests, request => Assert.Equal(Mp3Format.Draft, request.Format));
        Assert.InRange(_encoder.Requests.Count, 1, 9);
    }

    private static int Count(string text, string part)
    {
        var count = 0;
        for (var at = text.IndexOf(part, StringComparison.Ordinal); at >= 0; at = text.IndexOf(part, at + part.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    private static string Narration(string properties) =>
        $$"""{ "id": "audio", "type": "flowchemy.audio-narration", "version": 2, "position": { "x": 300, "y": 0 }, "properties": {{properties}} }""";

    // A 10-section report of about 2,000 words, written as a PDF by the app's own document writer.
    private async Task WriteReportAsync()
    {
        var markdown = new StringBuilder("# Field Service Report\n\n");
        for (var section = 0; section < Topics.Length; section++)
        {
            var topic = Topics[section];
            markdown.Append(System.Globalization.CultureInfo.InvariantCulture, $"## {section + 1}. {topic}\n\n");
            for (var paragraph = 0; paragraph < 3; paragraph++)
            {
                markdown.Append(System.Globalization.CultureInfo.InvariantCulture, $"This part of the {topic.ToLowerInvariant()} section looks at paragraph {paragraph + 1} of the work done by the field team this quarter. ");
                markdown.Append(System.Globalization.CultureInfo.InvariantCulture, $"The team recorded {(section * 7) + paragraph + 3} separate observations about {topic.ToLowerInvariant()} across the northern, southern and western regions. ");
                markdown.Append(System.Globalization.CultureInfo.InvariantCulture, $"Most of them were routine, but a few needed a follow-up visit and a short written note to the regional manager about {topic.ToLowerInvariant()}. ");
                markdown.Append(System.Globalization.CultureInfo.InvariantCulture, $"Overall the {topic.ToLowerInvariant()} results were in line with the plan agreed at the start of the year, with no change needed now.\n\n");
            }
        }

        var parsed = MarkdownBlocks.Parse(markdown.ToString());
        using var pdf = new MemoryStream();
        await _factory.Services.GetRequiredService<IDocumentWriter>().WritePdfAsync(new DocumentPlan("Field Service Report", parsed.Blocks), pdf, Ct);
        await File.WriteAllBytesAsync(Path.Join(Reports, "field-report.pdf"), pdf.ToArray(), Ct);
    }

    // Runs Audio Narration, after Presentation when deck is true, then Save to Store into Decks (or Reports without the
    // deck); linked feeds the deck package to it.
    private async Task<List<RunEvent>> RunAsync(Guid projectId, RunMode mode, string narration, bool linked, bool useCache = true, bool deck = true)
    {
        var deckWidget = deck ? """
            { "id": "deck", "type": "flowchemy.presentation", "version": 2, "position": { "x": 0, "y": 0 }, "properties": {
                "store": "$store:Steering", "folder": "Q3", "storyboard": "storyboard.txt", "fileName": "steering-q3" } },
            """ : string.Empty;
        var links = linked ? """{ "from": "deck.deck", "to": "audio.deck" },""" : string.Empty;
        var save = $$"""
            ,{ "id": "save", "type": "flowchemy.save-to-store", "version": 1, "position": { "x": 600, "y": 0 }, "properties": {
                "store": "$store:Steering", "path": "{{(deck ? "Decks" : "Reports")}}" } }
            """;
        var workflow = ProjectSerializer.Read($$"""
            {
              "format": "flowchemy.project",
              "formatVersion": 1,
              "name": "Demo",
              "workflows": [ { "id": "main", "name": "Main", "widgets": [
                {{deckWidget}}
                {{narration}}
                {{save}}
              ], "links": [ {{links}} { "from": "audio.audio", "to": "save.files" }, { "from": "audio.transcriptFile", "to": "save.files" } ] } ]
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
