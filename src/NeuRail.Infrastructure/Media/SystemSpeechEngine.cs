using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Readiness;
using NeuRail.Infrastructure.Tools;

namespace NeuRail.Infrastructure.Media;

/// <summary>
/// The operating system's own voices (M13.4d, DEC-099): on Windows the installed SAPI voices through Windows PowerShell
/// 5.1 and System.Speech, with word timings from the engine; on macOS <c>say</c>, with word timings estimated. Local, so
/// Confidential text may go to it. NeuRail's own script and the text go into work-folder files, never arguments.
/// </summary>
/// <param name="programs">Starts PowerShell or <c>say</c>.</param>
/// <param name="platform">Which system's voices.</param>
public sealed partial class SystemSpeechEngine(MediaPrograms programs, SystemVoicePlatform platform) : ISpeechEngine
{
    /// <summary>The longest synthesis, before the program is stopped.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

    /// <summary>How long a voice list is kept before it is asked for again.</summary>
    public static readonly TimeSpan ListLifetime = TimeSpan.FromMinutes(10);

    /// <summary>The highest number of voices listed.</summary>
    public const int MaxVoices = 200;

    /// <summary>The PowerShell command that lists the enabled Windows voices, one <c>name|gender|culture</c> line each.</summary>
    public const string WindowsListCommand =
        "Add-Type -AssemblyName System.Speech; $s = New-Object System.Speech.Synthesis.SpeechSynthesizer; " +
        "foreach ($v in $s.GetInstalledVoices()) { if ($v.Enabled) { $i = $v.VoiceInfo; '{0}|{1}|{2}' -f $i.Name, $i.Gender, $i.Culture.Name } }; $s.Dispose()";

    private const string ScriptFile = "say.ps1";
    private const string TextFile = "say.txt";
    private const string SettingsFile = "say.json";
    private const string WavFile = "say.wav";
    private const string WordsFile = "say.words.txt";

    // Speaks say.txt with the voice and rate in say.json into a 22.05 kHz 16-bit mono WAV, and writes each word's
    // character position, length and audio position (ms), which the engine raises as SpeakProgress events.
    private const string WindowsScript = """
        $ErrorActionPreference = 'Stop'
        Add-Type -AssemblyName System.Speech
        $here = (Get-Location).Path
        $settings = [System.IO.File]::ReadAllText((Join-Path $here 'say.json'), [System.Text.Encoding]::UTF8) | ConvertFrom-Json
        $text = [System.IO.File]::ReadAllText((Join-Path $here 'say.txt'), [System.Text.Encoding]::UTF8)
        $synth = New-Object System.Speech.Synthesis.SpeechSynthesizer
        try {
            $synth.SelectVoice([string]$settings.voice)
            $synth.Rate = [int]$settings.rate
            $format = New-Object System.Speech.AudioFormat.SpeechAudioFormatInfo(22050, [System.Speech.AudioFormat.AudioBitsPerSample]::Sixteen, [System.Speech.AudioFormat.AudioChannel]::Mono)
            $synth.SetOutputToWaveFile((Join-Path $here 'say.wav'), $format)
            $null = Register-ObjectEvent -InputObject $synth -EventName SpeakProgress -SourceIdentifier NeuRailWords
            $synth.Speak($text)
            $synth.SetOutputToNull()
            $lines = foreach ($event in @(Get-Event -SourceIdentifier NeuRailWords -ErrorAction SilentlyContinue)) {
                $a = $event.SourceEventArgs
                '{0},{1},{2}' -f $a.CharacterPosition, $a.CharacterCount, [long]$a.AudioPosition.TotalMilliseconds
            }
            [System.IO.File]::WriteAllLines((Join-Path $here 'say.words.txt'), [string[]]@($lines))
        }
        finally {
            Unregister-Event -SourceIdentifier NeuRailWords -ErrorAction SilentlyContinue
            $synth.Dispose()
        }
        """;

    // The voices macOS speaks with commonly, by gender (say -v ? doesn't say).
    private static readonly HashSet<string> MacFemale = new(StringComparer.OrdinalIgnoreCase) { "Samantha", "Ava", "Allison", "Susan", "Victoria", "Karen", "Moira", "Tessa", "Fiona", "Zoe" };
    private static readonly HashSet<string> MacMale = new(StringComparer.OrdinalIgnoreCase) { "Alex", "Daniel", "Fred", "Tom", "Oliver", "Aaron", "Rishi" };

    // Listing starts PowerShell (seconds), so lists are kept per program for a while; engines are made per run.
    private static readonly Lock ListLock = new();
    private static readonly Dictionary<string, (DateTimeOffset At, IReadOnlyList<SpeechVoice> Voices)> Listed = new(StringComparer.Ordinal);

    /// <summary>The platform whose voices this server has, or <see langword="null"/> (Linux uses Flite).</summary>
    public static SystemVoicePlatform? Current => OperatingSystem.IsWindows() ? SystemVoicePlatform.Windows : OperatingSystem.IsMacOS() ? SystemVoicePlatform.MacOs : null;

    /// <inheritdoc />
    public string Name => platform == SystemVoicePlatform.Windows ? "windows-voices" : "macos-say";

    /// <inheritdoc />
    public bool IsLocal => true;

    /// <inheritdoc />
    public async Task<IReadOnlyList<SpeechVoice>> ListVoicesAsync(CancellationToken cancellationToken)
    {
        var program = await programs.FindAsync(EnvironmentDetector.SystemVoice, cancellationToken).ConfigureAwait(false) ?? string.Empty;
        lock (ListLock)
        {
            if (Listed.TryGetValue(program, out var listed) && DateTimeOffset.UtcNow - listed.At < ListLifetime)
            {
                return listed.Voices;
            }
        }

        var start = platform == SystemVoicePlatform.Windows
            ? new ProgramStart("powershell", ["-NoProfile", "-NonInteractive", "-Command", WindowsListCommand], TimeSpan.FromSeconds(30), null, null)
            : new ProgramStart("say", ["-v", "?"], TimeSpan.FromSeconds(30), null, null);
        var result = await programs.RunAsync(EnvironmentDetector.SystemVoice, Label, start, cancellationToken).ConfigureAwait(false);
        var text = Encoding.UTF8.GetString(result.Output);
        var voices = platform == SystemVoicePlatform.Windows ? ParseWindows(text) : ParseMac(text);
        lock (ListLock)
        {
            Listed[program] = (DateTimeOffset.UtcNow, voices);
        }

        return voices;
    }

    /// <inheritdoc />
    public async Task<SpeechClip> SynthesizeAsync(SpeechRequest request, Stream wav, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(wav);
        var voices = await ListVoicesAsync(cancellationToken).ConfigureAwait(false);
        var voice = voices.FirstOrDefault(item => item.Id == request.VoiceId)
            ?? throw new WidgetException($"This server has no voice \"{request.VoiceId}\".", "Choose Female or Male; the Environment page lists the voices.");
        var result = await programs.RunAsync(EnvironmentDetector.SystemVoice, Label, Start(platform, request with { VoiceId = voice.Id }), cancellationToken).ConfigureAwait(false);
        if (!result.Files.TryGetValue(WavFile, out var bytes))
        {
            throw new WidgetException($"The {Label} wrote no audio.", "Check the voices on the server (Environment page).");
        }

        var audio = WavAudio.Read(bytes);
        await wav.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
        if (result.Files.TryGetValue(WordsFile, out var words) && Words(Encoding.UTF8.GetString(words), request.Text, audio.Duration) is { } timed)
        {
            return new SpeechClip(audio.Duration, audio.SampleRate, audio.Channels, timed, WordTimingSource.Engine);
        }

        return new SpeechClip(audio.Duration, audio.SampleRate, audio.Channels, WordTimings.Estimate(request.Text, audio.Duration), WordTimingSource.Estimated);
    }

    /// <summary>What the program is started with: NeuRail's arguments only; the text, voice and rate in files.</summary>
    /// <param name="platform">Which system.</param>
    /// <param name="request">What to say, with a listed voice.</param>
    /// <returns>The start.</returns>
    /// <exception cref="WidgetException">The text is too long.</exception>
    internal static ProgramStart Start(SystemVoicePlatform platform, SpeechRequest request)
    {
        if (request.Text.Length > SpeechRequest.MaxTextLength)
        {
            throw new WidgetException($"The text to say is longer than {SpeechRequest.MaxTextLength} characters.", "Split it into shorter beats.");
        }

        var rate = Math.Clamp(request.Rate, 0.5, 2);
        var text = Encoding.UTF8.GetBytes(request.Text);
        if (platform == SystemVoicePlatform.Windows)
        {
            var settings = JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object> { ["voice"] = request.VoiceId, ["rate"] = SapiRate(rate) });
            return new ProgramStart("powershell", ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", ScriptFile], Timeout, null, null)
            {
                InputFiles = new Dictionary<string, ReadOnlyMemory<byte>>
                {
                    [ScriptFile] = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(WindowsScript)).ToArray(),
                    [TextFile] = text,
                    [SettingsFile] = settings,
                },
                OutputFiles = [WavFile, WordsFile],
                MaxOutputFileBytes = WavAudio.MaxBytes,
            };
        }

        return new ProgramStart(
            "say",
            ["-v", request.VoiceId, "-r", ((int)Math.Round(175 * rate)).ToString(CultureInfo.InvariantCulture), "-f", TextFile, "-o", WavFile, "--file-format=WAVE", "--data-format=LEI16@22050"],
            Timeout,
            null,
            null)
        {
            InputFiles = new Dictionary<string, ReadOnlyMemory<byte>> { [TextFile] = text },
            OutputFiles = [WavFile],
            MaxOutputFileBytes = WavAudio.MaxBytes,
        };
    }

    /// <summary>SAPI's rate (−10…10, where ±10 is three times faster or slower) for a speed factor.</summary>
    /// <param name="rate">The speed, 1 being normal.</param>
    /// <returns>The SAPI rate.</returns>
    internal static int SapiRate(double rate) => Math.Clamp((int)Math.Round(10 * Math.Log(Math.Clamp(rate, 1 / 3.0, 3)) / Math.Log(3)), -10, 10);

    /// <summary>Reads the Windows voice list (<c>name|gender|culture</c> lines).</summary>
    /// <param name="text">The probe's output.</param>
    /// <returns>The voices.</returns>
    internal static IReadOnlyList<SpeechVoice> ParseWindows(string text) =>
    [
        .. text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.Split('|'))
            .Where(parts => parts.Length == 3 && parts[0].Length is > 0 and <= 200 && Gender(parts[1]) is not null)
            .Select(parts => new SpeechVoice(parts[0], parts[0], Gender(parts[1])!.Value, parts[2].Length > 0 ? parts[2] : "*", IsLocal: true))
            .DistinctBy(voice => voice.Id)
            .Take(MaxVoices),
    ];

    /// <summary>Reads macOS's <c>say -v ?</c> list (<c>Name  en_US  # Hello</c> lines).</summary>
    /// <param name="text">The output.</param>
    /// <returns>The common voices, gendered from a built-in list; others are left out, as voices are chosen by gender.</returns>
    internal static IReadOnlyList<SpeechVoice> ParseMac(string text) =>
    [
        .. text.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => MacVoiceLine().Match(line))
            .Where(match => match.Success && (MacFemale.Contains(match.Groups["name"].Value.Trim()) || MacMale.Contains(match.Groups["name"].Value.Trim())))
            .Select(match =>
            {
                var name = match.Groups["name"].Value.Trim();
                return new SpeechVoice(name, name, MacFemale.Contains(name) ? VoiceGender.Female : VoiceGender.Male, match.Groups["lang"].Value.Replace('_', '-'), IsLocal: true);
            })
            .DistinctBy(voice => voice.Id)
            .Take(MaxVoices),
    ];

    /// <summary>The engine's word timings, when they cover the text in order; else <see langword="null"/>.</summary>
    /// <param name="lines">Each word's <c>position,length,milliseconds</c>.</param>
    /// <param name="text">The text said.</param>
    /// <param name="duration">The clip's length.</param>
    /// <returns>The timings, or <see langword="null"/> to estimate them.</returns>
    internal static IReadOnlyList<WordTiming>? Words(string lines, string text, TimeSpan duration)
    {
        var marks = new List<(int From, int Length, TimeSpan At)>();
        foreach (var line in lines.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = line.Split(',');
            if (parts.Length != 3
                || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var from)
                || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var length)
                || !long.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var ms)
                || length <= 0 || from + length > text.Length
                || (marks.Count > 0 && (from < marks[^1].From || ms < marks[^1].At.TotalMilliseconds)))
            {
                return null;
            }

            marks.Add((from, length, TimeSpan.FromMilliseconds(Math.Min(ms, duration.TotalMilliseconds))));
        }

        // Complete enough: at least half the words an estimate finds, so a cut-off list doesn't steer the drawing.
        if (marks.Count == 0 || marks.Count * 2 < WordTimings.Estimate(text, duration).Count)
        {
            return null;
        }

        return
        [
            .. marks.Select((mark, index) =>
            {
                var end = index + 1 < marks.Count ? marks[index + 1].At : duration;
                return new WordTiming(mark.At, end > mark.At ? end - mark.At : TimeSpan.Zero, mark.From, mark.From + mark.Length);
            }),
        ];
    }

    // Voices are chosen by gender (Female or Male), so a voice of neither (SAPI's Neutral or NotSet) is left out.
    private static VoiceGender? Gender(string value) => value.Trim() switch
    {
        "Female" => VoiceGender.Female,
        "Male" => VoiceGender.Male,
        _ => null,
    };

    private string Label => platform == SystemVoicePlatform.Windows ? "Windows voice" : "macOS voice";

    [GeneratedRegex(@"^(?<name>\S.*?)\s{2,}(?<lang>[a-z]{2,3}[_-][A-Za-z0-9]+)\s+#", RegexOptions.CultureInvariant, 500)]
    private static partial Regex MacVoiceLine();
}

/// <summary>Which operating system's voices <see cref="SystemSpeechEngine"/> uses.</summary>
public enum SystemVoicePlatform
{
    /// <summary>Windows' SAPI voices through System.Speech.</summary>
    Windows,

    /// <summary>macOS's <c>say</c>.</summary>
    MacOs,
}
