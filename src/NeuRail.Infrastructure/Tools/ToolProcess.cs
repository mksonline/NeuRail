using System.Diagnostics;
using System.Text;
using NeuRail.Infrastructure.Data;

namespace NeuRail.Infrastructure.Tools;

/// <summary>What to start for one tool run.</summary>
/// <param name="Language">The script's language.</param>
/// <param name="Interpreter">The interpreter's full path.</param>
/// <param name="Script">The script.</param>
/// <param name="Input">What the script reads on standard input: a JSON object of its inputs.</param>
/// <param name="Environment">The variables set besides the clean minimum, such as API keys a tool declares.</param>
/// <param name="Timeout">The time limit.</param>
/// <param name="MaxOutputBytes">The most bytes of standard output.</param>
/// <param name="MaxErrorCharacters">The most characters of standard error kept.</param>
/// <param name="IsolationCommand">The command that cuts the network, such as <c>unshare</c>; <see langword="null"/> when the tool may use the network or the machine can't isolate it.</param>
/// <param name="WorkRoot">The folder that holds the run's working folder; the system's temp folder when <see langword="null"/>.</param>
public sealed record ToolProcessStart(
    ToolLanguage Language,
    string Interpreter,
    string Script,
    string Input,
    IReadOnlyDictionary<string, string> Environment,
    TimeSpan Timeout,
    int MaxOutputBytes,
    int MaxErrorCharacters,
    string? IsolationCommand,
    string? WorkRoot);

/// <summary>How a tool's process ended.</summary>
/// <param name="ExitCode">Its exit code; -1 when it was stopped.</param>
/// <param name="Output">Its standard output, UTF-8.</param>
/// <param name="Error">The start of its standard error.</param>
/// <param name="TimedOut">Whether it was stopped at the time limit.</param>
/// <param name="OutputTooLarge">Whether it was stopped for writing more than the output limit.</param>
/// <param name="Duration">How long it ran.</param>
public sealed record ToolProcessResult(int ExitCode, string Output, string Error, bool TimedOut, bool OutputTooLarge, TimeSpan Duration);

/// <summary>
/// Runs a tool's script in a process of its own (Q14, DEC-033): a working folder of its own that is deleted afterwards,
/// a clean environment (no server variables, so no connection strings or keys leak in), its inputs as JSON on standard
/// input, a time limit and an output limit, and the whole process tree stopped at either limit or when the run is
/// cancelled. Without network permission the script runs under the operating system's network isolation when the
/// machine has one: <c>unshare --net</c> on Linux, <c>sandbox-exec</c> on macOS.
/// </summary>
public static partial class ToolProcess
{
    /// <summary>The macOS sandbox profile: everything a script normally does, but no network.</summary>
    public const string MacProfile = "(version 1)(allow default)(deny network*)";

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Runs a script and waits for it.</summary>
    /// <param name="start">What to run.</param>
    /// <param name="cancellationToken">Cancels the run; the process tree is stopped.</param>
    /// <returns>How it ended.</returns>
    public static async Task<ToolProcessResult> RunAsync(ToolProcessStart start, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(start);
        var folder = CreateWorkFolder(start.WorkRoot);
        try
        {
            var scriptPath = Path.Combine(folder, start.Language == ToolLanguage.Python ? "script.py" : "script.ps1");
            await File.WriteAllTextAsync(scriptPath, ScriptText(start), Utf8, cancellationToken).ConfigureAwait(false);
            return await RunProcessAsync(start, folder, scriptPath, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            DeleteWorkFolder(folder);
        }
    }

    /// <summary>The program and arguments for a run, isolation included.</summary>
    /// <param name="start">What to run.</param>
    /// <param name="scriptPath">The script file.</param>
    /// <returns>The program, then its arguments.</returns>
    internal static IReadOnlyList<string> CommandLine(ToolProcessStart start, string scriptPath)
    {
        var command = new List<string>();
        if (start.IsolationCommand is { } isolation)
        {
            command.Add(isolation);
            command.AddRange(OperatingSystem.IsMacOS() ? ["-p", MacProfile] : ["--user", "--map-root-user", "--net", "--"]);
        }

        command.Add(start.Interpreter);
        command.AddRange(start.Language == ToolLanguage.Python
            ? ["-I", "-X", "utf8", scriptPath]
            : ["-NoLogo", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", scriptPath]);
        return command;
    }

    /// <summary>The clean environment of a run: only what interpreters need, pointed at the working folder.</summary>
    /// <param name="folder">The working folder.</param>
    /// <param name="declared">The tool's own variables.</param>
    /// <returns>The variables.</returns>
    internal static Dictionary<string, string> CleanEnvironment(string folder, IReadOnlyDictionary<string, string> declared)
    {
        var variables = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["PATH"] = Environment.GetEnvironmentVariable("PATH") ?? string.Empty,
            ["HOME"] = folder,
            ["TMPDIR"] = folder,
            ["TEMP"] = folder,
            ["TMP"] = folder,
            ["PYTHONIOENCODING"] = "utf-8",
            ["POWERSHELL_TELEMETRY_OPTOUT"] = "1",
            ["POWERSHELL_UPDATECHECK"] = "Off",
            ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
        };
        if (OperatingSystem.IsWindows())
        {
            variables["SYSTEMROOT"] = Environment.GetEnvironmentVariable("SYSTEMROOT") ?? @"C:\Windows";
            variables["WINDIR"] = variables["SYSTEMROOT"];
            variables["PATHEXT"] = ".COM;.EXE;.BAT;.CMD";
            variables["USERPROFILE"] = folder;
            variables["APPDATA"] = folder;
            variables["LOCALAPPDATA"] = folder;
        }
        else
        {
            variables["LANG"] = "C.UTF-8";
        }

        foreach (var (name, value) in declared)
        {
            variables[name] = value;
        }

        return variables;
    }

    private static string ScriptText(ToolProcessStart start) =>
        start.Language == ToolLanguage.PowerShell
            ? "[Console]::InputEncoding = [Console]::OutputEncoding = $OutputEncoding = [System.Text.UTF8Encoding]::new($false); " + start.Script
            : start.Script;

    private static async Task<ToolProcessResult> RunProcessAsync(ToolProcessStart start, string folder, string scriptPath, CancellationToken cancellationToken)
    {
        var command = CommandLine(start, scriptPath);
        var info = new ProcessStartInfo(command[0])
        {
            WorkingDirectory = folder,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardErrorEncoding = Utf8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in command.Skip(1))
        {
            info.ArgumentList.Add(argument);
        }

        info.Environment.Clear();
        foreach (var (name, value) in CleanEnvironment(folder, start.Environment))
        {
            info.Environment[name] = value;
        }

        var clock = Stopwatch.StartNew();
        using var process = Process.Start(info) ?? throw new InvalidOperationException("The tool's process didn't start.");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(start.Timeout);
        var tooLarge = false;
        try
        {
            var output = ReadCappedAsync(process.StandardOutput.BaseStream, start.MaxOutputBytes, () => { tooLarge = true; Stop(process); }, limit.Token);
            var error = ReadErrorAsync(process.StandardError, start.MaxErrorCharacters, limit.Token);
            try
            {
                await process.StandardInput.WriteAsync(start.Input.AsMemory(), limit.Token).ConfigureAwait(false);
                process.StandardInput.Close();
            }
            catch (IOException)
            {
                // The script exited without reading its input: its exit code tells the rest.
            }

            await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
            var bytes = await output.ConfigureAwait(false);
            var errorText = await error.ConfigureAwait(false);
            return new ToolProcessResult(tooLarge ? -1 : process.ExitCode, Utf8.GetString(bytes), errorText, false, tooLarge, clock.Elapsed);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            Stop(process);
            return new ToolProcessResult(-1, string.Empty, string.Empty, !tooLarge, tooLarge, clock.Elapsed);
        }
        finally
        {
            Stop(process);
        }
    }

    internal static async Task<byte[]> ReadCappedAsync(Stream stream, int maxBytes, Action exceeded, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > maxBytes)
            {
                exceeded();
                return [];
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    internal static async Task<string> ReadErrorAsync(StreamReader reader, int maxCharacters, CancellationToken cancellationToken)
    {
        var kept = new StringBuilder();
        var chunk = new char[4096];
        int read;
        while ((read = await reader.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            // Keep the end: an interpreter's last lines say what went wrong.
            kept.Append(chunk, 0, read);
            if (kept.Length > maxCharacters * 2)
            {
                kept.Remove(0, kept.Length - maxCharacters);
            }
        }

        return kept.Length > maxCharacters ? kept.ToString(kept.Length - maxCharacters, maxCharacters) : kept.ToString();
    }

    internal static void Stop(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            // It exited meanwhile, or can't be stopped any further.
        }
    }

    // Without a configured folder each run gets a new one from the system (mkdtemp: a random name, 0700 on Unix), so no
    // shared parent in the temp folder exists that another local account could create first and own. A configured
    // folder is the administrator's: NeuRail only adds each run's folder inside it.
    internal static string CreateWorkFolder(string? root)
    {
        if (string.IsNullOrWhiteSpace(root))
        {
            return Directory.CreateTempSubdirectory("neurail-tool-").FullName;
        }

        var folder = Path.Combine(root, Guid.NewGuid().ToString("N"));
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(folder);
        }
        else
        {
            Directory.CreateDirectory(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        return folder;
    }

    internal static void DeleteWorkFolder(string folder)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                if (Directory.Exists(folder))
                {
                    Directory.Delete(folder, recursive: true);
                }

                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // A process that was just stopped may still hold a file for a moment.
                Thread.Sleep(100);
            }
        }
    }
}
