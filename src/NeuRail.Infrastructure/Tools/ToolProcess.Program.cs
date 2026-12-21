using System.Diagnostics;

namespace NeuRail.Infrastructure.Tools;

/// <summary>
/// What to start for a declared program (M13.2 V1): a program the administrator installed and the detector found (FFmpeg,
/// Flite), with fixed arguments NeuRail builds itself. User text never becomes an argument: it goes into
/// <see cref="InputFiles"/> or standard input.
/// </summary>
/// <param name="Program">The program's full path, from the environment detector.</param>
/// <param name="Arguments">The arguments; file names in them are names in the work folder.</param>
/// <param name="Timeout">The time limit.</param>
/// <param name="IsolationCommand">The command that cuts the network, or <see langword="null"/>.</param>
/// <param name="WorkRoot">The folder that holds the run's working folder; the system's temp folder when <see langword="null"/>.</param>
public sealed record ProgramStart(string Program, IReadOnlyList<string> Arguments, TimeSpan Timeout, string? IsolationCommand, string? WorkRoot)
{
    /// <summary>Files written into the work folder before the program starts: plain names only.</summary>
    public IReadOnlyDictionary<string, ReadOnlyMemory<byte>> InputFiles { get; init; } = new Dictionary<string, ReadOnlyMemory<byte>>();

    /// <summary>Writes the program's standard input as a stream (back-pressured by the pipe); null closes it at once.</summary>
    public Func<Stream, CancellationToken, Task>? WriteInput { get; init; }

    /// <summary>The work-folder files to read back once the program ended, plain names only.</summary>
    public IReadOnlyList<string> OutputFiles { get; init; } = [];

    /// <summary>The most bytes of standard output kept; more stops the program.</summary>
    public int MaxOutputBytes { get; init; } = 1024 * 1024;

    /// <summary>The largest output file read back; a larger one fails the run.</summary>
    public long MaxOutputFileBytes { get; init; } = 2L * 1024 * 1024 * 1024;

    /// <summary>The most characters of standard error kept (its end).</summary>
    public int MaxErrorCharacters { get; init; } = 2000;
}

/// <summary>How a declared program ended.</summary>
/// <param name="ExitCode">Its exit code; -1 when it was stopped.</param>
/// <param name="Output">Its standard output.</param>
/// <param name="Error">The end of its standard error.</param>
/// <param name="TimedOut">Whether it was stopped at the time limit.</param>
/// <param name="OutputTooLarge">Whether it was stopped for writing more than the output limit.</param>
/// <param name="Files">The output files it wrote, by name; a missing one is left out.</param>
/// <param name="Duration">How long it ran.</param>
public sealed record ProgramResult(int ExitCode, byte[] Output, string Error, bool TimedOut, bool OutputTooLarge, IReadOnlyDictionary<string, byte[]> Files, TimeSpan Duration)
{
    /// <summary>Whether it ended normally with exit code 0.</summary>
    public bool Succeeded => ExitCode == 0 && !TimedOut && !OutputTooLarge;
}

/// <content>The declared-program start (M13.2 V1): streamed standard input and output files in the work folder.</content>
public static partial class ToolProcess
{
    /// <summary>Runs a declared program in its own work folder (deleted afterwards) with a clean environment, and waits for it.</summary>
    /// <param name="start">What to run.</param>
    /// <param name="cancellationToken">Cancels the run; the process tree is stopped.</param>
    /// <returns>How it ended, with the output files read back.</returns>
    /// <exception cref="ArgumentException">A file name isn't a plain name.</exception>
    public static async Task<ProgramResult> RunProgramAsync(ProgramStart start, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(start);
        foreach (var name in start.InputFiles.Keys.Concat(start.OutputFiles))
        {
            if (!IsPlainName(name))
            {
                throw new ArgumentException($"\"{name}\" isn't a plain file name.", nameof(start));
            }
        }

        var folder = CreateWorkFolder(start.WorkRoot);
        try
        {
            foreach (var (name, content) in start.InputFiles)
            {
                await File.WriteAllBytesAsync(Path.Combine(folder, name), content, cancellationToken).ConfigureAwait(false);
            }

            var result = await RunProgramProcessAsync(start, folder, cancellationToken).ConfigureAwait(false);
            var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            if (result.Succeeded)
            {
                foreach (var name in start.OutputFiles)
                {
                    var path = Path.Combine(folder, name);
                    var info = new FileInfo(path);
                    if (!info.Exists)
                    {
                        continue;
                    }

                    if (info.Length > start.MaxOutputFileBytes)
                    {
                        return result with { ExitCode = -1, OutputTooLarge = true };
                    }

                    files[name] = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
                }
            }

            return result with { Files = files };
        }
        finally
        {
            DeleteWorkFolder(folder);
        }
    }

    /// <summary>The program and arguments for a declared start, isolation included.</summary>
    /// <param name="start">What to run.</param>
    /// <returns>The program, then its arguments.</returns>
    internal static IReadOnlyList<string> ProgramCommandLine(ProgramStart start)
    {
        var command = new List<string>();
        if (start.IsolationCommand is { } isolation)
        {
            command.Add(isolation);
            command.AddRange(OperatingSystem.IsMacOS() ? ["-p", MacProfile] : ["--user", "--map-root-user", "--net", "--"]);
        }

        command.Add(start.Program);
        command.AddRange(start.Arguments);
        return command;
    }

    /// <summary>Whether a name is a plain file name: no folder, no <c>..</c>, nothing a shell or path could read as more.</summary>
    /// <param name="name">The name.</param>
    /// <returns>Whether it is plain.</returns>
    internal static bool IsPlainName(string name) =>
        !string.IsNullOrWhiteSpace(name) && name.Length <= 64 && !name.StartsWith('.') && !name.EndsWith('.')
        && name.All(letter => char.IsAsciiLetterOrDigit(letter) || letter is '-' or '_' or '.')
        && !ReservedNames.Contains(name.Split('.')[0]);

    // Windows device names, refused on every platform so a name means the same file everywhere.
    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    private static async Task<ProgramResult> RunProgramProcessAsync(ProgramStart start, string folder, CancellationToken cancellationToken)
    {
        var command = ProgramCommandLine(start);
        var info = new ProcessStartInfo(command[0])
        {
            WorkingDirectory = folder,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in command.Skip(1))
        {
            info.ArgumentList.Add(argument);
        }

        info.Environment.Clear();
        foreach (var (name, value) in CleanEnvironment(folder, new Dictionary<string, string>()))
        {
            info.Environment[name] = value;
        }

        var clock = Stopwatch.StartNew();
        using var process = Process.Start(info) ?? throw new InvalidOperationException("The program didn't start.");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(start.Timeout);
        var tooLarge = false;
        try
        {
            var output = ReadCappedAsync(process.StandardOutput.BaseStream, start.MaxOutputBytes, () => { tooLarge = true; Stop(process); }, limit.Token);
            var error = ReadErrorAsync(process.StandardError, start.MaxErrorCharacters, limit.Token);
            try
            {
                if (start.WriteInput is { } write)
                {
                    await write(process.StandardInput.BaseStream, limit.Token).ConfigureAwait(false);
                }

                process.StandardInput.Close();
            }
            catch (IOException)
            {
                // The program stopped reading (it failed or finished early): its exit code tells the rest.
            }

            await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
            var bytes = await output.ConfigureAwait(false);
            var errorText = await error.ConfigureAwait(false);
            return new ProgramResult(tooLarge ? -1 : process.ExitCode, bytes, errorText, false, tooLarge, new Dictionary<string, byte[]>(), clock.Elapsed);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            Stop(process);
            return new ProgramResult(-1, [], string.Empty, !tooLarge, tooLarge, new Dictionary<string, byte[]>(), clock.Elapsed);
        }
        finally
        {
            Stop(process);
        }
    }
}
