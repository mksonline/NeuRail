using System.Text;
using System.Text.Json.Nodes;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Media;
using NeuRail.Infrastructure.Readiness;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Infrastructure.Tests.Media;

/// <summary>
/// The system's own voices (M13.4d): Windows voices through Windows PowerShell and System.Speech, macOS <c>say</c>, run
/// as declared programs (stand-ins here, so the tests pass without either), and the derived local voice status.
/// </summary>
public sealed class SystemSpeechEngineTests : IAsyncLifetime
{
    private const string WindowsList = "Microsoft David Desktop|Male|en-US\nMicrosoft Zira Desktop|Female|en-US\n";

    private TestHost _host = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static byte[] Clip => WavAudio.Silence(TimeSpan.FromSeconds(2), 22050, 1).ToWav();

    public async ValueTask InitializeAsync() => _host = await TestHost.StartAsync();

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Fact]
    public void ParseWindows_Lines_KeepsWellFormedVoicesOnce()
    {
        var voices = SystemSpeechEngine.ParseWindows(WindowsList + "broken line\r\nMicrosoft Zira Desktop|Female|en-US\nOdd|Neutral|en-US\n|Male|en-US\nAny|Female|\n");

        Assert.Equal(
            [("Microsoft David Desktop", VoiceGender.Male, "en-US"), ("Microsoft Zira Desktop", VoiceGender.Female, "en-US"), ("Any", VoiceGender.Female, "*")],
            voices.Select(voice => (voice.Id, voice.Gender, voice.Language)));
        Assert.All(voices, voice => Assert.True(voice.IsLocal));
    }

    [Fact]
    public void ParseMac_SayList_GendersTheCommonVoices()
    {
        var voices = SystemSpeechEngine.ParseMac("Alex                en_US    # Most people recognize me by my voice.\nSamantha            en_US    # Hello, my name is Samantha.\nSamantha            en_US    # Again\nGood News           en_US    # Hello\nAmélie              fr_CA    # Bonjour\nnot a voice line\n");

        Assert.Equal(
            [("Alex", VoiceGender.Male, "en-US"), ("Samantha", VoiceGender.Female, "en-US")],
            voices.Select(voice => (voice.Id, voice.Gender, voice.Language)));
    }

    [Theory]
    [InlineData(1.0, 0)]
    [InlineData(3.0, 10)]
    [InlineData(0.25, -10)]
    [InlineData(2.0, 6)]
    [InlineData(0.5, -6)]
    public void SapiRate_Speed_MapsToSapisScale(double rate, int expected) => Assert.Equal(expected, SystemSpeechEngine.SapiRate(rate));

    [Fact]
    public void Words_EngineMarks_BecomeTimingsUpToTheNextWord()
    {
        var words = SystemSpeechEngine.Words("0,7,0\n8,4,600\n13,6,900\n", "Revenue grew always.", TimeSpan.FromSeconds(2))!;

        Assert.Equal(
            [(0, 7, 0.0, 0.6), (8, 12, 0.6, 0.3), (13, 19, 0.9, 1.1)],
            words.Select(word => (word.From, word.To, Math.Round(word.Start.TotalSeconds, 3), Math.Round(word.Length.TotalSeconds, 3))));
    }

    [Theory]
    [InlineData("")]
    [InlineData("0,7,0\n")]
    [InlineData("0,7,500\n8,4,100\n13,6,900\n")]
    [InlineData("8,4,0\n0,7,100\n13,6,900\n")]
    [InlineData("0,7,0\n8,40,600\n13,6,900\n")]
    [InlineData("0,7,0\n8,x,600\n13,6,900\n")]
    [InlineData("0,7,0\n8,0,600\n13,6,900\n")]
    [InlineData("0,7\n8,4,600\n13,6,900\n")]
    public void Words_IncompleteOrOutOfOrder_AreEstimatedInstead(string lines) =>
        Assert.Null(SystemSpeechEngine.Words(lines, "Revenue grew always.", TimeSpan.FromSeconds(2)));

    [Fact]
    public void Start_Windows_PutsTheTextVoiceAndRateInFilesAndOnlyNeuRailsArguments()
    {
        var start = SystemSpeechEngine.Start(SystemVoicePlatform.Windows, new SpeechRequest("Hi'; Remove-Item C:\\ -Recurse", "Microsoft Zira Desktop", "en-US") { Rate = 2 });

        Assert.Equal(["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", "say.ps1"], start.Arguments);
        Assert.Equal("Hi'; Remove-Item C:\\ -Recurse", Encoding.UTF8.GetString(start.InputFiles["say.txt"].Span));
        var settings = JsonNode.Parse(start.InputFiles["say.json"].ToArray())!;
        Assert.Equal(("Microsoft Zira Desktop", 6), (settings["voice"]!.GetValue<string>(), settings["rate"]!.GetValue<int>()));
        Assert.Contains("SpeakProgress", Encoding.UTF8.GetString(start.InputFiles["say.ps1"].Span), StringComparison.Ordinal);
        Assert.Equal(["say.wav", "say.words.txt"], start.OutputFiles);
        Assert.Equal(WavAudio.MaxBytes, start.MaxOutputFileBytes);
    }

    [Fact]
    public void Start_MacOs_PassesTheVoiceAndWordsPerMinuteAndTheTextInAFile()
    {
        var start = SystemSpeechEngine.Start(SystemVoicePlatform.MacOs, new SpeechRequest("-o /etc/passwd", "Samantha", "en-US") { Rate = 0.8 });

        Assert.Equal(["-v", "Samantha", "-r", "140", "-f", "say.txt", "-o", "say.wav", "--file-format=WAVE", "--data-format=LEI16@22050"], start.Arguments);
        Assert.Equal("-o /etc/passwd", Encoding.UTF8.GetString(start.InputFiles["say.txt"].Span));
        Assert.Equal(["say.wav"], start.OutputFiles);
    }

    [Fact]
    public void Start_TooLong_IsRefused() =>
        Assert.Throws<WidgetException>(() => SystemSpeechEngine.Start(SystemVoicePlatform.Windows, new SpeechRequest(new string('a', SpeechRequest.MaxTextLength + 1), "Zira", "en-US")));

    [Fact]
    public async Task SynthesizeAsync_WindowsVoice_ListsVoicesAndKeepsTheWavWithEngineTimings()
    {
        using var program = Voices(words: "0,7,0\r\n8,4,700\r\n13,6,1200");
        Pin(program.Path);
        var engine = new SystemSpeechEngine(_host.Services.GetRequiredService<MediaPrograms>(), SystemVoicePlatform.Windows);
        using var wav = new MemoryStream();

        var voices = await engine.ListVoicesAsync(Token);
        var clip = await engine.SynthesizeAsync(new SpeechRequest("Revenue grew always.", "Microsoft Zira Desktop", "en-US"), wav, Token);

        Assert.Equal(("windows-voices", true), (engine.Name, engine.IsLocal));
        Assert.Equal(["Microsoft David Desktop", "Microsoft Zira Desktop"], voices.Select(voice => voice.Id));
        Assert.Equal(TimeSpan.FromSeconds(2), clip.Duration);
        Assert.Equal((WordTimingSource.Engine, 3), (clip.Timings, clip.Words.Count));
        Assert.Equal(TimeSpan.FromMilliseconds(700), clip.Words[1].Start);
        Assert.Equal(Clip, wav.ToArray());
    }

    [Fact]
    public async Task SynthesizeAsync_NoWordMarks_EstimatesTimings()
    {
        using var program = Voices(words: null);
        Pin(program.Path);
        var engine = new SystemSpeechEngine(_host.Services.GetRequiredService<MediaPrograms>(), SystemVoicePlatform.Windows);

        var clip = await engine.SynthesizeAsync(new SpeechRequest("Revenue grew always.", "Microsoft David Desktop", "en-US"), Stream.Null, Token);

        Assert.Equal((WordTimingSource.Estimated, 3), (clip.Timings, clip.Words.Count));
    }

    [Fact]
    public async Task SynthesizeAsync_UnknownVoiceOrNoAudio_SaysWhat()
    {
        using var program = new FakeProgram("if exist say.txt (exit /b 0) else (echo Microsoft Zira Desktop^|Female^|en-US)", "if [ -f say.txt ]; then exit 0; else echo 'Microsoft Zira Desktop|Female|en-US'; fi");
        Pin(program.Path);
        var engine = new SystemSpeechEngine(_host.Services.GetRequiredService<MediaPrograms>(), SystemVoicePlatform.Windows);

        var unknown = await Assert.ThrowsAsync<WidgetException>(() => engine.SynthesizeAsync(new SpeechRequest("Hi", "Microsoft Hacker", "en-US"), Stream.Null, Token));
        var silent = await Assert.ThrowsAsync<WidgetException>(() => engine.SynthesizeAsync(new SpeechRequest("Hi", "Microsoft Zira Desktop", "en-US"), Stream.Null, Token));

        Assert.Equal("This server has no voice \"Microsoft Hacker\".", unknown.Message);
        Assert.Equal("The Windows voice wrote no audio.", silent.Message);
    }

    [Fact]
    public async Task GetAsync_LocalWithSystemVoices_UsesThemOnWindowsAndMacOsElseFlite()
    {
        using var program = Voices(words: null);
        Pin(program.Path, flite: program.Path);
        await using var scope = _host.CreateScope();

        var engine = (await scope.ServiceProvider.GetRequiredService<ISpeechEngines>().GetAsync(SpeechSource.Local, Token))!;

        var expected = OperatingSystem.IsWindows() ? "windows-voices" : OperatingSystem.IsMacOS() ? "macos-say" : FliteSpeechEngine.EngineName;
        Assert.Equal((expected, true), (engine.Name, engine.IsLocal));
    }

    [Fact]
    public async Task FindAsync_LocalVoice_IsDerivedFromTheSystemVoicesThenFlite()
    {
        var detector = _host.Services.GetRequiredService<EnvironmentDetector>();
        Pin("voices", flite: "flite", count: "2 voices");
        var system = await detector.FindAsync(EnvironmentDetector.LocalVoice, Token);
        Pin(null, flite: "flite");
        var flite = await detector.FindAsync(EnvironmentDetector.LocalVoice, Token);
        Pin(null, flite: null);
        var none = await detector.FindAsync(EnvironmentDetector.LocalVoice, Token);

        Assert.Equal((true, OperatingSystem.IsMacOS() ? "macOS voices (2)" : "Windows voices (2)", "voices"), (system!.Found, system.Version, system.ExecutablePath));
        Assert.Equal((true, "Flite 2.2", "flite"), (flite!.Found, flite.Version, flite.ExecutablePath));
        Assert.False(none!.Found);
        Assert.Null(await detector.FindAsync("no-such-component", Token));
    }

    [Fact]
    public void Components_SystemAndLocalVoice_AreListedForTheEnvironmentPage()
    {
        var ids = EnvironmentDetector.Components.Select(component => component.Id).ToList();

        Assert.True(ids.IndexOf(EnvironmentDetector.LocalVoice) > ids.IndexOf(EnvironmentDetector.SystemVoice));
        Assert.True(ids.IndexOf(EnvironmentDetector.SystemVoice) > ids.IndexOf(EnvironmentDetector.Flite));
        Assert.Empty(EnvironmentDetector.Components.First(component => component.Id == EnvironmentDetector.LocalVoice).Candidates);
        Assert.Equal(OperatingSystem.IsLinux(), EnvironmentDetector.Components.First(component => component.Id == EnvironmentDetector.SystemVoice).Candidates.Count == 0);
    }

    // Lists two Windows voices when started without say.txt, else copies the clip and writes any word marks.
    private static FakeProgram Voices(string? words)
    {
        var program = new FakeProgram(
            "if exist say.txt (copy /y \"%~dp0clip.wav\" say.wav >nul" + (words is null ? string.Empty : " & copy /y \"%~dp0words.txt\" say.words.txt >nul") + ") else (type \"%~dp0list.txt\")",
            "if [ -f say.txt ]; then cp \"$HERE/clip.wav\" say.wav;" + (words is null ? string.Empty : " cp \"$HERE/words.txt\" say.words.txt;") + " else cat \"$HERE/list.txt\"; fi");
        program.Add("clip.wav", Clip);
        program.Add("list.txt", Encoding.UTF8.GetBytes(WindowsList));
        if (words is not null)
        {
            program.Add("words.txt", Encoding.UTF8.GetBytes(words));
        }

        return program;
    }

    private void Pin(string? voices, string? flite = null, string count = "2 voices") =>
        _host.Services.GetRequiredService<EnvironmentDetector>().Pin(
        [
            new ComponentStatus(EnvironmentDetector.Components.First(component => component.Id == EnvironmentDetector.Flite), flite is not null, flite is null ? null : "2.2", "flite", flite),
            new ComponentStatus(EnvironmentDetector.Components.First(component => component.Id == EnvironmentDetector.SystemVoice), voices is not null, voices is null ? null : count, "powershell", voices),
        ]);
}
