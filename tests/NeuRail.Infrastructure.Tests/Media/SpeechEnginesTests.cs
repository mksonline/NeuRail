using System.Text.Json.Nodes;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Credentials;
using NeuRail.Infrastructure.Media;
using NeuRail.Infrastructure.Readiness;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Infrastructure.Tests.Media;

/// <summary>
/// Doodle Video's voices (M13.2 V2, V3): the local Flite voice run as a declared program, an OpenAI-compatible speech
/// endpoint reached through the outbound guard, and choosing between them by the Voice source credential.
/// </summary>
public sealed class SpeechEnginesTests : IAsyncLifetime
{
    private TestHost _host = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static byte[] Clip => WavAudio.Silence(TimeSpan.FromSeconds(1.5), 16000, 1).ToWav();

    public async ValueTask InitializeAsync() => _host = await TestHost.StartAsync();

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Fact]
    public void Start_Request_PutsTheTextInAFileAndOnlyNeuRailsArguments()
    {
        var start = FliteSpeechEngine.Start(new SpeechRequest("Hello -o /etc/x; rm", "rms", "en-US") { Rate = 0.8 });

        Assert.Equal(["-f", "say.txt", "-voice", "rms", "--setf", "duration_stretch=1.25", "-o", "say.wav"], start.Arguments);
        Assert.Equal("Hello -o /etc/x; rm", System.Text.Encoding.UTF8.GetString(start.InputFiles["say.txt"].Span));
        Assert.Equal(["say.wav"], start.OutputFiles);
        Assert.Equal(WavAudio.MaxBytes, start.MaxOutputFileBytes);
    }

    [Fact]
    public void Start_UnknownVoiceOrTooLong_IsRefused()
    {
        Assert.Throws<WidgetException>(() => FliteSpeechEngine.Start(new SpeechRequest("Hi", "kal", "en-US")));
        Assert.Throws<WidgetException>(() => FliteSpeechEngine.Start(new SpeechRequest(new string('a', SpeechRequest.MaxTextLength + 1), "slt", "en-US")));
    }

    [Fact]
    public async Task GetAsync_LocalWithoutFlite_IsNull()
    {
        Pin(flite: null);
        await using var scope = _host.CreateScope();

        Assert.Null(await scope.ServiceProvider.GetRequiredService<ISpeechEngines>().GetAsync(SpeechSource.Local, Token));
    }

    [Fact]
    public async Task SynthesizeAsync_Flite_RunsTheProgramAndKeepsItsWav()
    {
        using var program = new FakeProgram("copy /y \"%~dp0clip.wav\" say.wav >nul", "cp \"$HERE/clip.wav\" say.wav");
        program.Add("clip.wav", Clip);
        Pin(program.Path);
        await using var scope = _host.CreateScope();
        var engine = (await scope.ServiceProvider.GetRequiredService<ISpeechEngines>().GetAsync(SpeechSource.Local, Token))!;
        using var wav = new MemoryStream();

        var clip = await engine.SynthesizeAsync(new SpeechRequest("Revenue grew every quarter.", "slt", "en-US"), wav, Token);

        Assert.Equal(("flite", true), (engine.Name, engine.IsLocal));
        Assert.Equal(2, (await engine.ListVoicesAsync(Token)).Count);
        Assert.Equal(TimeSpan.FromSeconds(1.5), clip.Duration);
        Assert.Equal(WordTimingSource.Estimated, clip.Timings);
        Assert.Equal(4, clip.Words.Count);
        Assert.Equal(Clip, wav.ToArray());
    }

    [Theory]
    [InlineData("exit /b 0", "exit 0", "Flite wrote no audio.")]
    [InlineData("exit /b 4", "exit 4", "Flite failed (exit code 4).")]
    public async Task SynthesizeAsync_FliteWithoutAudio_SaysWhat(string windows, string unix, string message)
    {
        using var program = new FakeProgram(windows, unix);
        Pin(program.Path);
        var engine = new FliteSpeechEngine(_host.Services.GetRequiredService<MediaPrograms>());

        var error = await Assert.ThrowsAsync<WidgetException>(() => engine.SynthesizeAsync(new SpeechRequest("Hi", "slt", "en-US"), Stream.Null, Token));

        Assert.Equal(message, error.Message);
    }

    [Fact]
    public async Task RunAsync_MissingOrUnstartableProgram_SaysSo()
    {
        var programs = _host.Services.GetRequiredService<MediaPrograms>();
        var start = FliteSpeechEngine.Start(new SpeechRequest("Hi", "slt", "en-US"));
        Pin(flite: null);
        var missing = await Assert.ThrowsAsync<WidgetException>(() => programs.RunAsync(EnvironmentDetector.Flite, "Flite", start, Token));
        Pin(Path.Combine(Path.GetTempPath(), "neurail-no-such-program", "flite"));

        var unstartable = await Assert.ThrowsAsync<WidgetException>(() => programs.RunAsync(EnvironmentDetector.Flite, "Flite", start, Token));

        Assert.Equal("Flite isn't installed on this server.", missing.Message);
        Assert.Contains("PATH", missing.Recommendation, StringComparison.Ordinal);
        Assert.Equal("Flite didn't start.", unstartable.Message);
    }

    [Fact]
    public async Task RunAsync_SlowProgram_SaysItWasStopped()
    {
        using var program = new FakeProgram("ping -n 30 127.0.0.1 >nul", "sleep 30");
        Pin(program.Path);
        var start = FliteSpeechEngine.Start(new SpeechRequest("Hi", "slt", "en-US")) with { Timeout = TimeSpan.FromMilliseconds(500) };

        var error = await Assert.ThrowsAsync<WidgetException>(() => _host.Services.GetRequiredService<MediaPrograms>().RunAsync(EnvironmentDetector.Flite, "Flite", start, Token));

        Assert.StartsWith("Flite took longer than", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SynthesizeAsync_OpenAiCompatible_PostsTheTextWithTheKeyAndKeepsTheWav()
    {
        await using var server = await FakeModelServer.StartAsync(app => app.MapPost("/v1/audio/speech", () => Results.Bytes(Clip, "audio/wav")));
        await AddAsync("Speech", server.BaseUrl + "v1", "sk-test");
        await using var scope = _host.CreateScope();
        var engine = (await scope.ServiceProvider.GetRequiredService<ISpeechEngines>().GetAsync(new SpeechSource(new CredentialRef("Speech")), Token))!;
        using var wav = new MemoryStream();

        var clip = await engine.SynthesizeAsync(new SpeechRequest("Q3 is up.", "onyx", "fr-FR") { Rate = 9 }, wav, Token);

        Assert.Equal(("Speech", true), (engine.Name, engine.IsLocal));
        Assert.Equal(Clip, wav.ToArray());
        Assert.Equal(TimeSpan.FromSeconds(1.5), clip.Duration);
        var request = Assert.Single(server.Requests);
        Assert.Equal("Bearer sk-test", request.Authorization);
        var body = JsonNode.Parse(request.Body)!;
        Assert.Equal(("tts-1", "Q3 is up.", "onyx", "wav", 4.0), (body["model"]!.GetValue<string>(), body["input"]!.GetValue<string>(), body["voice"]!.GetValue<string>(), body["response_format"]!.GetValue<string>(), body["speed"]!.GetValue<double>()));
    }

    [Theory]
    [InlineData(401, "\"Speech\" refused the API key for speech.")]
    [InlineData(403, "\"Speech\" refused the API key for speech.")]
    [InlineData(404, "\"Speech\" has no speech endpoint (audio/speech).")]
    [InlineData(429, "\"Speech\" is rate limiting speech requests.")]
    [InlineData(500, "\"Speech\" answered 500 to a speech request.")]
    public async Task SynthesizeAsync_RefusedRequest_SaysWhyWithoutTheKey(int status, string message)
    {
        await using var server = await FakeModelServer.StartAsync(app => app.MapPost("/v1/audio/speech", () => Results.Text("sk-test is wrong", statusCode: status)));
        await AddAsync("Speech", server.BaseUrl + "v1/", "sk-test");
        var engine = await EngineAsync("Speech");

        var error = await Assert.ThrowsAsync<WidgetException>(() => engine.SynthesizeAsync(new SpeechRequest("Hi", "nova", "en-US"), Stream.Null, Token));

        Assert.Equal(message, error.Message);
        Assert.DoesNotContain("sk-test", error.Message + error.Recommendation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SynthesizeAsync_UnreachableServer_IsAProviderError()
    {
        await AddAsync("Speech", "http://127.0.0.1:1/v1", null);
        var engine = await EngineAsync("Speech");

        var error = await Assert.ThrowsAsync<WidgetException>(() => engine.SynthesizeAsync(new SpeechRequest("Hi", "nova", "en-US"), Stream.Null, Token));

        Assert.Contains("\"Speech\"", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Request_NoKeyUnknownVoiceOrTooLong_IsShapedOrRefused()
    {
        await AddAsync("Speech", "http://127.0.0.1:1/v1", null);
        var engine = (OpenAiCompatibleSpeechEngine)await EngineAsync("Speech");

        using var request = engine.Request(new SpeechRequest("Hi", "nova", "en-US"));

        Assert.Null(request.Headers.Authorization);
        Assert.Equal("audio/speech", request.RequestUri!.OriginalString);
        Assert.Throws<WidgetException>(() => engine.Request(new SpeechRequest("Hi", "alloy", "en-US")));
        Assert.Throws<WidgetException>(() => engine.Request(new SpeechRequest(new string('a', SpeechRequest.MaxTextLength + 1), "nova", "en-US")));
        Assert.All(await engine.ListVoicesAsync(Token), voice => Assert.Equal("*", voice.Language));
    }

    // R10.3: the speech request carries the key too, so it goes through the same binding as a chat.
    [Fact]
    public async Task GetAsync_CredentialBoundToAnotherHost_IsRefusedAndNothingIsSent()
    {
        await using var server = await FakeModelServer.StartAsync(app => app.MapPost("/v1/audio/speech", () => Results.Bytes(Clip, "audio/wav")));
        await _host.AddAssistantAsync("Speech", OpenAICompatibleCredentialKind.KindId, $$"""{"baseUrl":"{{server.BaseUrl}}v1"}""", "sk-test", hosts: "api.openai.com");

        var error = await Assert.ThrowsAsync<WidgetException>(() => EngineAsync("Speech"));

        Assert.StartsWith("The credential \"Speech\" is bound to api.openai.com,", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("sk-test", error.Message + error.Recommendation, StringComparison.Ordinal);
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task GetAsync_UnknownAssistantOrAnotherProvider_IsRefused()
    {
        await _host.AddAssistantAsync("Echo", "echo");

        var unknown = await Assert.ThrowsAsync<WidgetException>(() => EngineAsync("Nope"));
        var other = await Assert.ThrowsAsync<WidgetException>(() => EngineAsync("Echo"));

        Assert.Equal("This workspace has no assistant named \"Nope\".", unknown.Message);
        Assert.Contains("isn't an OpenAI-compatible one", other.Message, StringComparison.Ordinal);
    }

    private async Task<ISpeechEngine> EngineAsync(string name)
    {
        await using var scope = _host.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<ISpeechEngines>().GetAsync(new SpeechSource(new CredentialRef(name)), Token))!;
    }

    private void Pin(string? flite) =>
        _host.Services.GetRequiredService<EnvironmentDetector>().Pin(
        [
            new ComponentStatus(EnvironmentDetector.Components.First(component => component.Id == EnvironmentDetector.Flite), flite is not null, flite is null ? null : "2.2", "flite", flite),
        ]);

    private Task AddAsync(string name, string baseUrl, string? key) =>
        _host.AddAssistantAsync(name, OpenAICompatibleCredentialKind.KindId, $$"""{"baseUrl":"{{baseUrl}}"}""", key);
}
