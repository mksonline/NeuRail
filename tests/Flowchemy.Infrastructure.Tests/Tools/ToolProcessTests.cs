using Flowchemy.Infrastructure.Data;
using Flowchemy.Infrastructure.Readiness;
using Flowchemy.Infrastructure.Tools;
using Microsoft.Extensions.Time.Testing;

namespace Flowchemy.Infrastructure.Tests.Tools;

/// <summary>
/// A tool runs in a process of its own (DEC-033): a clean environment, an empty working folder that is deleted, its
/// inputs on standard input, and a time limit and an output limit that stop the whole process. The tests that start a
/// real interpreter run where Python 3 is installed.
/// </summary>
public sealed class ToolProcessTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void CreateWorkFolder_WithoutAFolder_GivesEachRunItsOwnTempFolder()
    {
        var first = ToolProcess.CreateWorkFolder(null);
        var second = ToolProcess.CreateWorkFolder(" ");
        try
        {
            Assert.NotEqual(first, second);
            Assert.Equal(Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar), Path.GetDirectoryName(first));
            Assert.StartsWith("flowchemy-tool-", Path.GetFileName(first), StringComparison.Ordinal);
            Assert.Empty(Directory.EnumerateFileSystemEntries(first));
            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(first));
            }
        }
        finally
        {
            Directory.Delete(first);
            Directory.Delete(second);
        }
    }

    [Fact]
    public void CreateWorkFolder_ConfiguredFolder_AddsTheRunsFolderInsideIt()
    {
        var root = Directory.CreateTempSubdirectory("flowchemy-test-").FullName;
        try
        {
            var folder = ToolProcess.CreateWorkFolder(root);

            Assert.Equal(root, Path.GetDirectoryName(folder));
            Assert.True(Directory.Exists(folder));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void CommandLine_Python_IsolatedModeAndUtf8()
    {
        var command = ToolProcess.CommandLine(Start(ToolLanguage.Python, "py"), "s.py");

        Assert.Equal(["py", "-I", "-X", "utf8", "s.py"], command);
    }

    [Fact]
    public void CommandLine_PowerShell_NoProfileNonInteractive()
    {
        var command = ToolProcess.CommandLine(Start(ToolLanguage.PowerShell, "pwsh"), "s.ps1");

        Assert.Equal(["pwsh", "-NoLogo", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", "s.ps1"], command);
    }

    [Fact]
    public void CommandLine_Isolated_RunsTheInterpreterUnderTheIsolationCommand()
    {
        var command = ToolProcess.CommandLine(Start(ToolLanguage.Python, "py") with { IsolationCommand = "isolate" }, "s.py");

        Assert.Equal("isolate", command[0]);
        Assert.Equal(["py", "-I", "-X", "utf8", "s.py"], command.TakeLast(5));
        Assert.Contains(OperatingSystem.IsMacOS() ? ToolProcess.MacProfile : "--net", command);
    }

    [Fact]
    public void CleanEnvironment_HasNoServerVariables_AndPointsHomeAtTheWorkFolder()
    {
        Environment.SetEnvironmentVariable("FLOWCHEMY_TEST_SECRET", "secret");
        try
        {
            var variables = ToolProcess.CleanEnvironment("work", new Dictionary<string, string> { ["OPENAI_KEY"] = "sk-1" });

            Assert.DoesNotContain("FLOWCHEMY_TEST_SECRET", variables.Keys);
            Assert.Equal(("work", "work", "sk-1"), (variables["HOME"], variables["TEMP"], variables["OPENAI_KEY"]));
            Assert.True(variables.ContainsKey("PATH"));
        }
        finally
        {
            Environment.SetEnvironmentVariable("FLOWCHEMY_TEST_SECRET", null);
        }
    }

    [Fact]
    public async Task RunAsync_Python_ReadsInputsAndPrintsInACleanFolderThatIsDeleted()
    {
        var python = await PythonAsync();
        var script = "import json, os, sys\ninputs = json.load(sys.stdin)\nprint(len(inputs['text'].split()), len(os.listdir('.')), os.environ.get('FLOWCHEMY_LEAK', '-'), os.getcwd())";
        Environment.SetEnvironmentVariable("FLOWCHEMY_LEAK", "leaked");
        try
        {
            var result = await ToolProcess.RunAsync(Start(ToolLanguage.Python, python, script) with { Input = "{\"text\":\"one two three\"}" }, Token);

            Assert.Equal(0, result.ExitCode);
            var parts = result.Output.Trim().Split(' ', 4);
            Assert.Equal(("3", "1", "-"), (parts[0], parts[1], parts[2]));
            Assert.False(Directory.Exists(parts[3]));
        }
        finally
        {
            Environment.SetEnvironmentVariable("FLOWCHEMY_LEAK", null);
        }
    }

    [Fact]
    public async Task RunAsync_LongerThanTheLimit_IsStopped()
    {
        var python = await PythonAsync();

        var result = await ToolProcess.RunAsync(Start(ToolLanguage.Python, python, "import time\ntime.sleep(30)") with { Timeout = TimeSpan.FromSeconds(1) }, Token);

        Assert.True(result.TimedOut);
        Assert.True(result.Duration < TimeSpan.FromSeconds(20));
    }

    [Fact]
    public async Task RunAsync_MoreOutputThanTheLimit_IsStopped()
    {
        var python = await PythonAsync();

        var result = await ToolProcess.RunAsync(Start(ToolLanguage.Python, python, "while True: print('x' * 1000)") with { MaxOutputBytes = 10_000 }, Token);

        Assert.True(result.OutputTooLarge);
        Assert.Equal(string.Empty, result.Output);
    }

    [Fact]
    public async Task RunAsync_Failing_KeepsTheEndOfTheErrorOutput()
    {
        var python = await PythonAsync();

        var result = await ToolProcess.RunAsync(Start(ToolLanguage.Python, python, "import sys\nsys.stderr.write('x' * 5000 + 'the end')\nsys.exit(3)") with { MaxErrorCharacters = 100 }, Token);

        Assert.Equal(3, result.ExitCode);
        Assert.Equal(100, result.Error.Length);
        Assert.EndsWith("the end", result.Error, StringComparison.Ordinal);
    }

    internal static ToolProcessStart Start(ToolLanguage language, string interpreter, string script = "print(1)") =>
        new(language, interpreter, script, "{}", new Dictionary<string, string>(), TimeSpan.FromSeconds(30), 1024 * 1024, 2000, null, null);

    internal static async Task<string> PythonAsync()
    {
        var found = await new EnvironmentDetector(new FakeTimeProvider()).FindAsync(EnvironmentDetector.Python, Token);
        if (found is not { Found: true, ExecutablePath: { } path })
        {
            Assert.Skip("Python 3 isn't installed on this machine.");
            throw new InvalidOperationException();
        }

        return path;
    }
}
