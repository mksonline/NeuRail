using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using NeuRail.Core.Runs;
using NeuRail.Core.Serialization;
using NeuRail.Core.Validation;
using NeuRail.TestKit.Media;
using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Tests.Api;

/// <summary>
/// The M13.4 demo with this machine's real tools (plan §10): the real environment detection, local voice (Windows or
/// macOS voices, else Flite), Skia frames and FFmpeg, through the real app. Opt-in with <c>NEURAIL_REALTOOLS=1</c>, as it
/// takes minutes and needs FFmpeg and a voice; skipped otherwise. It reports where the files went and how long each step
/// took, and opens no player.
/// </summary>
public sealed class RealToolsDemoTests : IAsyncLifetime
{
    private readonly NeuRailAppFactory _factory = new() { ImportBytes = 64 * 1024, RealTools = true };
    private readonly StringBuilder _report = new();
    private HttpClient _client = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static bool Enabled => Environment.GetEnvironmentVariable("NEURAIL_REALTOOLS") == "1";

    private string Q3 => Path.Join(_factory.DocumentsDirectory, "Steering", "Q3");

    private string Decks => Path.Join(_factory.DocumentsDirectory, "Steering", "Decks");

    public async ValueTask InitializeAsync()
    {
        if (!Enabled)
        {
            return;
        }

        _client = await _factory.SignedInClientAsync("ada@neurail.test");
        Directory.CreateDirectory(Q3);
        Directory.CreateDirectory(Decks);
        foreach (var (name, bytes) in SteeringFixture.Files())
        {
            await File.WriteAllBytesAsync(Path.Join(Q3, name), bytes, Ct);
        }

        var response = await _client.PostAsJsonAsync("api/v1/document-stores", new DocumentStoreInputDto("Steering", null, DocumentStoreKind.Local, "Documents", "Steering", true, true, [".txt", ".xlsx", ".pptx", ".pdf", ".png", ".jpg", ".mp4", ".srt", ".json", ".mp3", ".md"]), Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    public async ValueTask DisposeAsync()
    {
        if (_report.Length > 0)
        {
            TestContext.Current.SendDiagnosticMessage(_report.ToString());
        }

        // The store's files stay for the demo's reader when asked: NEURAIL_REALTOOLS_KEEP names a folder to copy them to.
        if (Enabled && Environment.GetEnvironmentVariable("NEURAIL_REALTOOLS_KEEP") is { Length: > 0 } keep && Directory.Exists(Decks))
        {
            Directory.CreateDirectory(keep);
            foreach (var file in Directory.GetFiles(Decks))
            {
                File.Copy(file, Path.Join(keep, Path.GetFileName(file)), overwrite: true);
            }

            await File.WriteAllTextAsync(Path.Join(keep, "report.txt"), _report.ToString(), CancellationToken.None);
        }

        await _factory.DisposeAsync();
    }

    [Fact]
    public async Task Run_SteeringDeckWithRealTools_DraftsFinalsFixesAndNarrates()
    {
        if (!Enabled)
        {
            Assert.Skip("Real tools: set NEURAIL_REALTOOLS=1 (needs FFmpeg and a local voice; takes minutes).");
        }

        var environment = await _client.GetFromJsonAsync<EnvironmentDto>("api/v1/environment", Ct);
        var voice = environment!.Components.Single(component => component.Id == "local-voice");
        var ffmpeg = environment.Components.Single(component => component.Id == "ffmpeg");
        Assert.True(ffmpeg.Found, "FFmpeg isn't installed.");
        Assert.True(voice.Found, "No local voice is installed.");
        Line($"Environment: FFmpeg {ffmpeg.Version ?? "found"}, local voice {voice.Version}");
        var projectId = await NeuRailAppFactory.CreateProjectAsync(_client, "Steering, real tools");

        // 1. Presentation, saved by Save to Store.
        var deck = await TimedAsync("1. Presentation → Save to Store", projectId, RunMode.Final, Deck());
        Assert.True(File.Exists(Path.Join(Decks, "steering-q3.pptx")));

        // 2. A 20 % Smart draft of the video with the local voice.
        var draft = await TimedAsync("2. Doodle Video draft (20 % Smart)", projectId, RunMode.Draft, Deck(video: true));
        var draftFile = Path.Join(Decks, "steering-q3.doodle.draft.mp4");
        Assert.True(IsMp4(draftFile), "The draft isn't an MP4.");
        Line($"   draft: {draftFile} ({new FileInfo(draftFile).Length:N0} bytes){Probe(draftFile)}");
        Assert.True(draft < TimeSpan.FromSeconds(60), $"The draft took {draft.TotalSeconds:F1} s (target under 60 s).");

        // 3. The final video with captions and the render plan.
        await TimedAsync("3. Doodle Video final", projectId, RunMode.Final, Deck(video: true));
        var video = Path.Join(Decks, "steering-q3.doodle.mp4");
        Assert.True(IsMp4(video), "The video isn't an MP4.");
        Assert.True(File.Exists(Path.Join(Decks, "steering-q3.doodle.srt")));
        Line($"   final: {video} ({new FileInfo(video).Length:N0} bytes){Probe(video)}");

        // 4. One sentence of slide 3 changed: one beat voiced and one scene drawn again, the rest reused.
        var storyboard = Path.Join(Q3, "storyboard.txt");
        var text = await File.ReadAllTextAsync(storyboard, Ct);
        Assert.Contains("Revenue grew every quarter this year.", text, StringComparison.Ordinal);
        await File.WriteAllTextAsync(storyboard, text.Replace("Revenue grew every quarter this year.", "Revenue grew in every quarter of this year.", StringComparison.Ordinal), Ct);
        var fix = await TimedAsync("4. One-slide fix (final again)", projectId, RunMode.Final, Deck(video: true));
        Assert.True(fix < TimeSpan.FromMinutes(1), $"The fix took {fix.TotalSeconds:F1} s (target under 1 min).");

        // 5. Audio Narration of the deck: a draft, then the MP3 with chapters.
        await TimedAsync("5a. Audio Narration draft (20 % Smart)", projectId, RunMode.Draft, Deck(audio: true));
        await TimedAsync("5b. Audio Narration final", projectId, RunMode.Final, Deck(audio: true));
        var mp3 = Path.Join(Decks, "steering-q3.narration.mp3");
        Assert.True(File.Exists(mp3), "No MP3 was saved.");
        Line($"   narration: {mp3} ({new FileInfo(mp3).Length:N0} bytes){Probe(mp3)}");
        Line($"Saved files: {string.Join(", ", Directory.GetFiles(Decks).Select(Path.GetFileName).Order(StringComparer.Ordinal))}");
    }

    private static bool IsMp4(string path) => File.Exists(path) && File.ReadAllBytes(path) is { Length: > 1000 } bytes && bytes.AsSpan(4, 4).SequenceEqual("ftyp"u8);

    // Asks ffprobe, when it is installed, for the streams; else nothing.
    private static string Probe(string path)
    {
        try
        {
            var start = new ProcessStartInfo("ffprobe") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            foreach (var argument in new[] { "-v", "error", "-show_entries", "stream=codec_name,width,height,r_frame_rate:format=duration", "-of", "compact=p=0:nk=1", path })
            {
                start.ArgumentList.Add(argument);
            }

            using var process = Process.Start(start)!;
            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit(30_000);
            return " · " + string.Join("; ", output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return string.Empty;
        }
    }

    private static string Deck(bool video = false, bool audio = false)
    {
        var widgets = new StringBuilder("""
            { "id": "deck", "type": "flowchemy.presentation", "version": 2, "position": { "x": 0, "y": 0 }, "properties": {
                "store": "$store:Steering", "folder": "Q3", "storyboard": "storyboard.txt", "fileName": "steering-q3" } },
            { "id": "save-deck", "type": "flowchemy.save-to-store", "version": 1, "position": { "x": 0, "y": 200 }, "properties": {
                "store": "$store:Steering", "path": "Decks" } }
            """);
        var links = new StringBuilder("""{ "from": "deck.deckFile", "to": "save-deck.files" }, { "from": "deck.handoutFile", "to": "save-deck.files" }""");
        if (video)
        {
            widgets.Append("""
                ,{ "id": "video", "type": "flowchemy.doodle-video", "version": 2, "position": { "x": 300, "y": 0 }, "properties": { "voice": "Female", "store": "$store:Steering" } }
                ,{ "id": "save-video", "type": "flowchemy.save-to-store", "version": 1, "position": { "x": 600, "y": 0 }, "properties": { "store": "$store:Steering", "path": "Decks" } }
                """);
            links.Append("""
                , { "from": "deck.deck", "to": "video.deck" }, { "from": "video.video", "to": "save-video.files" }
                , { "from": "video.captionsFile", "to": "save-video.files" }, { "from": "video.renderPlan", "to": "save-video.files" }
                """);
        }

        if (audio)
        {
            widgets.Append("""
                ,{ "id": "audio", "type": "flowchemy.audio-narration", "version": 2, "position": { "x": 300, "y": 300 }, "properties": { "voice": "Female", "mode": "Narrated", "store": "$store:Steering" } }
                ,{ "id": "save-audio", "type": "flowchemy.save-to-store", "version": 1, "position": { "x": 600, "y": 300 }, "properties": { "store": "$store:Steering", "path": "Decks" } }
                """);
            links.Append("""
                , { "from": "deck.deck", "to": "audio.deck" }, { "from": "audio.audio", "to": "save-audio.files" }, { "from": "audio.transcriptFile", "to": "save-audio.files" }
                """);
        }

        return $$"""
            { "format": "flowchemy.project", "formatVersion": 1, "name": "Demo",
              "workflows": [ { "id": "main", "name": "Main", "widgets": [ {{widgets}} ], "links": [ {{links}} ] } ] }
            """;
    }

    private void Line(string line) => _report.AppendLine(line);

    private async Task<TimeSpan> TimedAsync(string step, Guid projectId, RunMode mode, string project)
    {
        var workflow = ProjectSerializer.Read(project).Project!.Workflows[0];
        var started = Stopwatch.GetTimestamp();
        // Read the events as they come: a real final takes longer than the client's 100-second limit, which ends at the headers.
        using var request = new HttpRequestMessage(HttpMethod.Post, $"api/v1/projects/{projectId}/workflows/main/runs") { Content = JsonContent.Create(new RunRequestDto(workflow, UseCache: true) { Mode = mode }) };
        using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(Ct));
        var events = new List<RunEvent>();
        await foreach (var data in ServerSentEvents.ReadAsync(reader, Ct))
        {
            events.Add(JsonSerializer.Deserialize<RunEvent>(data, JsonSerializerOptions.Web)!);
        }

        var elapsed = Stopwatch.GetElapsedTime(started);
        var failures = string.Join(" | ", events.OfType<WidgetFailed>().Select(failed => $"{failed.WidgetId}: {failed.Message}")
            .Concat(events.OfType<IssueRaised>().Where(raised => raised.Issue.Severity == IssueSeverity.Error).Select(raised => $"{raised.Issue.Code} {raised.Issue.Message}")));
        Line($"{step}: {elapsed.TotalSeconds:F1} s{(failures.Length > 0 ? " · " + failures : string.Empty)}");
        foreach (var published in events.OfType<ResultPublished>().Where(published => published.WidgetId.StartsWith("save", StringComparison.Ordinal)))
        {
            Line($"   {published.WidgetId}: {published.Title}");
        }

        foreach (var trace in events.OfType<TraceRaised>().Where(raised => raised.Entry.Message.StartsWith("Voice", StringComparison.Ordinal) || raised.Entry.Message.Contains("reused", StringComparison.OrdinalIgnoreCase)).Take(6))
        {
            Line($"   trace: {trace.Entry.Message}");
        }

        Assert.True(failures.Length == 0, failures);
        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
        return elapsed;
    }
}
