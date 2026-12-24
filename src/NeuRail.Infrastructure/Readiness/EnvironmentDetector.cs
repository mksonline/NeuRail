using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace NeuRail.Infrastructure.Readiness;

/// <summary>A component NeuRail can use when the machine has it (R1.54, DEC-051).</summary>
/// <param name="Id">The id widgets name in <c>[Requires]</c>, such as <c>ocr</c>.</param>
/// <param name="Name">The name shown on the Environment page.</param>
/// <param name="Purpose">What NeuRail uses it for.</param>
/// <param name="Install">How to install it.</param>
/// <param name="Candidates">The commands to try, in order, each with its version argument.</param>
public sealed record EnvironmentComponent(string Id, string Name, string Purpose, string Install, IReadOnlyList<(string Command, string[] Arguments)> Candidates);

/// <summary>What the detector found for a component.</summary>
/// <param name="Component">The component.</param>
/// <param name="Found">Whether it works on this machine.</param>
/// <param name="Version">Its version, when found.</param>
/// <param name="Command">The command that answered, such as <c>python3</c>; never the server's full path.</param>
/// <param name="ExecutablePath">The program's full path, for the server's own use (the tool runner); never sent to the browser.</param>
public sealed record ComponentStatus(EnvironmentComponent Component, bool Found, string? Version, string? Command, string? ExecutablePath);

/// <summary>
/// Detects the external components NeuRail can use (R1.54, DEC-051): the interpreters tools need, an OCR program, an
/// office suite, and the operating system's network isolation for tools. Each candidate command is looked up on the
/// PATH and asked for its version, with a short time limit; a command that answers no version (such as Windows' Store
/// stub for <c>python</c>) counts as missing. Results are kept for <see cref="CacheLifetime"/>. Nothing is bundled
/// (DEC-053): NeuRail only detects what the administrator installed.
/// </summary>
/// <param name="timeProvider">The clock.</param>
public sealed partial class EnvironmentDetector(TimeProvider timeProvider)
{
    /// <summary>The id of PowerShell 7.</summary>
    public const string PowerShell = "pwsh";

    /// <summary>The id of Python 3.</summary>
    public const string Python = "python";

    /// <summary>The id of an OCR program (Tesseract).</summary>
    public const string Ocr = "ocr";

    /// <summary>The id of LibreOffice.</summary>
    public const string LibreOffice = "libreoffice";

    /// <summary>The id of FFmpeg, which encodes Doodle Video's segments and joins them (M13.2).</summary>
    public const string Ffmpeg = "ffmpeg";

    /// <summary>The id of Flite, the local voice of the media widgets (M13.2).</summary>
    public const string Flite = "flite";

    /// <summary>The id of the operating system's own voices (M13.4d): Windows voices through Windows PowerShell 5.1, or macOS <c>say</c>.</summary>
    public const string SystemVoice = "system-voice";

    /// <summary>The id of the local voice the media widgets use (M13.4d): the system's voices, else Flite. Derived, never probed.</summary>
    public const string LocalVoice = "local-voice";

    /// <summary>The id of the operating system's network isolation for tools.</summary>
    public const string NetworkIsolation = "network-isolation";

    /// <summary>How long a detection is kept before the next request checks again.</summary>
    public static readonly TimeSpan CacheLifetime = TimeSpan.FromMinutes(10);

    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(5);

    // Windows PowerShell 5.1 loading System.Speech can take far longer than a version flag, above all on a cold start.
    private static readonly TimeSpan VoiceProbeTimeout = TimeSpan.FromSeconds(30);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private IReadOnlyList<ComponentStatus>? _cached;
    private DateTimeOffset _detectedAt;
    private bool _pinned;

    /// <summary>Replaces detection with fixed results, for tests that must not depend on the machine.</summary>
    /// <param name="statuses">The results every later call returns.</param>
    internal void Pin(IReadOnlyList<ComponentStatus> statuses)
    {
        _cached = statuses;
        _pinned = true;
    }

    /// <summary>The components NeuRail knows, in the Environment page's order.</summary>
    public static IReadOnlyList<EnvironmentComponent> Components { get; } =
    [
        new(Python, "Python 3", "Runs Python tools (Run Tool, Agent).", "Install Python 3 from python.org or the system's package manager, and put it on the PATH.",
            [("python3", ["--version"]), ("python", ["--version"])]),
        new(PowerShell, "PowerShell 7", "Runs PowerShell tools (Run Tool, Agent).", "Install PowerShell 7 (pwsh) from Microsoft, and put it on the PATH.",
            [("pwsh", ["--version"])]),
        new(Ocr, "OCR (Tesseract)", "Reads the text of scanned PDF pages; NeuRail doesn't use it yet, and notes scanned pages instead.",
            "Install Tesseract OCR, and put it on the PATH.", [("tesseract", ["--version"])]),
        new(LibreOffice, "LibreOffice", "Converts and renders office documents in later widgets.", "Install LibreOffice, and put its program folder on the PATH.",
            [("soffice", ["--version"]), ("libreoffice", ["--version"])]),
        new(Ffmpeg, "FFmpeg", "Encodes and joins the videos of Doodle Video, reads the pictures it draws, and encodes the MP3s of Audio Narration.",
            "Install FFmpeg with H.264, AAC and MP3 (LAME) encoders (ffmpeg.org, or the system's package manager), and put it on the PATH.",
            [("ffmpeg", ["-hide_banner", "-version"])]),
        new(Flite, "Flite", "Speaks Doodle Video and Audio Narration on this server (English voices slt and rms).",
            "Install Flite (CMU) from the system's package manager or a build from the Flite project, and put it on the PATH. Or use an OpenAI-compatible speech credential.",
            [("flite", ["--version"])]),
        new(SystemVoice, "System voices", "Speak Doodle Video and Audio Narration on this server: Windows voices (System.Speech in Windows PowerShell 5.1) or macOS's say.",
            "Windows: add voices under Settings › Time & Language › Speech. macOS: voices under System Settings › Accessibility › Spoken Content. Linux uses Flite instead.",
            OperatingSystem.IsWindows() ? [("powershell", ["-NoProfile", "-NonInteractive", "-Command", Media.SystemSpeechEngine.WindowsListCommand])]
            : OperatingSystem.IsMacOS() ? [("say", ["-v", "?"])]
            : []),
        new(LocalVoice, "Local voice", "The voice Doodle Video and Audio Narration use when the Voice source is Local: the system voices, else Flite.",
            "Windows and macOS have voices built in. Linux: install Flite. Or use an OpenAI-compatible speech credential.", []),
        new(NetworkIsolation, "Network isolation for tools", "Keeps tools without network permission off the network.",
            "Linux: allow unprivileged user namespaces (unshare). macOS: sandbox-exec is built in. Windows has none; see Flowchemy:Tools:AllowWithoutNetworkIsolation.",
            OperatingSystem.IsLinux() ? [("unshare", ["--user", "--map-root-user", "--net", "true"])]
            : OperatingSystem.IsMacOS() ? [("sandbox-exec", ["-p", "(version 1)(allow default)", "/usr/bin/true"])]
            : []),
    ];

    /// <summary>Whether a path is a program the detector would run: a file, and on Windows not a 0-byte app execution alias.</summary>
    /// <param name="path">The candidate path.</param>
    /// <returns>Whether it can be run.</returns>
    internal static bool IsProgram(string path)
    {
        var file = new FileInfo(path);
        return file.Exists && (!OperatingSystem.IsWindows() || file.Length > 0);
    }

    /// <summary>The components and what was found, detected again when the last detection is older than <see cref="CacheLifetime"/>.</summary>
    /// <param name="refresh">Whether to detect again now.</param>
    /// <param name="cancellationToken">Cancels the detection.</param>
    /// <returns>One status per component.</returns>
    public async Task<IReadOnlyList<ComponentStatus>> DetectAsync(bool refresh, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_cached is not null && (_pinned || (!refresh && timeProvider.GetUtcNow() - _detectedAt < CacheLifetime)))
            {
                return _cached;
            }

            var found = new List<ComponentStatus>();
            foreach (var component in Components)
            {
                found.Add(component.Id == LocalVoice ? LocalVoiceStatus(found) : await DetectAsync(component, cancellationToken).ConfigureAwait(false));
            }

            _cached = found;
            _detectedAt = timeProvider.GetUtcNow();
            return found;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>The status of one component, from the latest detection.</summary>
    /// <param name="id">The component's id.</param>
    /// <param name="cancellationToken">Cancels the detection.</param>
    /// <returns>Its status, or <see langword="null"/> for an id the detector doesn't know.</returns>
    public async Task<ComponentStatus?> FindAsync(string id, CancellationToken cancellationToken)
    {
        var statuses = await DetectAsync(false, cancellationToken).ConfigureAwait(false);
        return statuses.FirstOrDefault(status => status.Component.Id == id) ?? (id == LocalVoice ? LocalVoiceStatus(statuses) : null);
    }

    /// <summary>The local voice from the system voices and Flite: the system's first, as the media widgets choose.</summary>
    /// <param name="statuses">What was detected.</param>
    /// <returns>The local voice's status, naming the voice.</returns>
    internal static ComponentStatus LocalVoiceStatus(IReadOnlyList<ComponentStatus> statuses)
    {
        var component = Components.First(item => item.Id == LocalVoice);
        if (statuses.FirstOrDefault(status => status.Component.Id == SystemVoice) is { Found: true } system)
        {
            var name = OperatingSystem.IsMacOS() ? "macOS voices" : "Windows voices";
            return new ComponentStatus(component, true, system.Version is { } count ? $"{name} ({count.Split(' ')[0]})" : name, system.Command, system.ExecutablePath);
        }

        if (statuses.FirstOrDefault(status => status.Component.Id == Flite) is { Found: true } flite)
        {
            return new ComponentStatus(component, true, flite.Version is { } version ? $"Flite {version}" : "Flite", flite.Command, flite.ExecutablePath);
        }

        return new ComponentStatus(component, false, null, null, null);
    }

    private static async Task<ComponentStatus> DetectAsync(EnvironmentComponent component, CancellationToken cancellationToken)
    {
        foreach (var (command, arguments) in component.Candidates)
        {
            if (FindOnPath(command) is not { } path)
            {
                continue;
            }

            var (exitCode, output) = await ProbeAsync(path, arguments, component.Id == SystemVoice ? VoiceProbeTimeout : ProbeTimeout, cancellationToken).ConfigureAwait(false);
            if (component.Id == NetworkIsolation)
            {
                if (exitCode == 0)
                {
                    return new ComponentStatus(component, true, null, command, path);
                }

                continue;
            }

            // The system voices are found when at least one is installed; the count stands in for a version.
            if (component.Id == SystemVoice)
            {
                var voices = OperatingSystem.IsMacOS() ? Media.SystemSpeechEngine.ParseMac(output).Count : Media.SystemSpeechEngine.ParseWindows(output).Count;
                if (exitCode == 0 && voices > 0)
                {
                    return new ComponentStatus(component, true, voices == 1 ? "1 voice" : $"{voices} voices", command, path);
                }

                continue;
            }

            if (exitCode == 0 && VersionPattern().Match(output) is { Success: true } version)
            {
                return new ComponentStatus(component, true, version.Value, command, path);
            }

            // FFmpeg's own builds name a date or a git revision instead of a version number.
            if (exitCode == 0 && component.Id == Ffmpeg && output.Contains("ffmpeg version", StringComparison.OrdinalIgnoreCase))
            {
                return new ComponentStatus(component, true, null, command, path);
            }
        }

        return new ComponentStatus(component, false, null, null, null);
    }

    /// <summary>Finds a command on the PATH, with the PATHEXT extensions on Windows.</summary>
    /// <param name="command">The command, without a folder.</param>
    /// <returns>Its full path, or <see langword="null"/>.</returns>
    internal static string? FindOnPath(string command)
    {
        var extensions = OperatingSystem.IsWindows()
            ? (System.Environment.GetEnvironmentVariable("PATHEXT") ?? ".EXE;.CMD;.BAT").Split(';', StringSplitOptions.RemoveEmptyEntries)
            : [string.Empty];
        foreach (var folder in (System.Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var extension in extensions)
            {
                // Only real programs: .exe on Windows (a .cmd or .bat would run through the command interpreter).
                if (OperatingSystem.IsWindows() && !extension.Equals(".EXE", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string candidate;
                try
                {
                    candidate = Path.Join(folder.Trim('"'), command + extension);
                }
                catch (ArgumentException)
                {
                    continue;
                }

                if (Path.IsPathFullyQualified(candidate) && IsProgram(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    private static async Task<(int ExitCode, string Output)> ProbeAsync(string path, string[] arguments, TimeSpan limit, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(path)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(limit);
        Process? process = null;
        try
        {
            process = Process.Start(start);
            if (process is null)
            {
                return (-1, string.Empty);
            }

            process.StandardInput.Close();
            var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var error = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            return (process.ExitCode, (await output.ConfigureAwait(false)) + "\n" + (await error.ConfigureAwait(false)));
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return (-1, string.Empty);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The probe's own time limit: a program that doesn't answer counts as missing.
            return (-1, string.Empty);
        }
        finally
        {
            if (process is { HasExited: false })
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                    // It exited meanwhile.
                }
            }

            process?.Dispose();
        }
    }

    [GeneratedRegex(@"\d+\.\d+(\.\d+)?", RegexOptions.None, 1000)]
    private static partial Regex VersionPattern();

    /// <summary>Whether a detected version is at least a minimum, comparing numbers part by part.</summary>
    /// <param name="version">The detected version, such as <c>3.12.6</c>.</param>
    /// <param name="minimum">The minimum, such as <c>3.10</c>; <see langword="null"/> for any.</param>
    /// <returns>Whether it is enough.</returns>
    public static bool Meets(string? version, string? minimum) =>
        minimum is null || (Version.TryParse(version, out var found) && Version.TryParse(minimum, out var least) && found >= least);

    /// <summary>The operating system, for the Environment page.</summary>
    public static string Platform => RuntimeInformation.OSDescription;
}
