namespace NeuRail.Infrastructure.Tests.Media;

/// <summary>
/// A stand-in program for declared-program tests: a batch file on Windows, a shell script elsewhere, in a temp folder of
/// its own with any side files, so the tests run on every machine without FFmpeg or Flite.
/// </summary>
internal sealed class FakeProgram : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("neurail-fake-program-");

    /// <summary>Writes the program.</summary>
    /// <param name="windows">The batch file's lines (after <c>@echo off</c>); <c>%~dp0</c> is its folder.</param>
    /// <param name="unix">The shell script's lines; <c>$HERE</c> is its folder.</param>
    public FakeProgram(string windows, string unix)
    {
        if (OperatingSystem.IsWindows())
        {
            Path = System.IO.Path.Combine(_folder.FullName, "fake.cmd");
            File.WriteAllText(Path, "@echo off\r\n" + windows.ReplaceLineEndings("\r\n") + "\r\n");
        }
        else
        {
            Path = System.IO.Path.Combine(_folder.FullName, "fake.sh");
            File.WriteAllText(Path, "#!/bin/sh\nHERE=$(dirname \"$0\")\n" + unix.ReplaceLineEndings("\n") + "\n");
            File.SetUnixFileMode(Path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    /// <summary>The program's path.</summary>
    public string Path { get; }

    /// <summary>Puts a side file next to the program.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="content">Its bytes.</param>
    public void Add(string name, byte[] content) => File.WriteAllBytes(System.IO.Path.Combine(_folder.FullName, name), content);

    public void Dispose() => _folder.Delete(recursive: true);
}
