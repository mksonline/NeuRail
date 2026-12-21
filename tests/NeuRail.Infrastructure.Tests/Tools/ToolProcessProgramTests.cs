using System.Text;
using NeuRail.Infrastructure.Tests.Media;
using NeuRail.Infrastructure.Tools;

namespace NeuRail.Infrastructure.Tests.Tools;

/// <summary>
/// The declared-program start (M13.2 V1): a program found by the server, fixed arguments, input files and streamed
/// standard input in a work folder of its own, output files read back with a size cap, and plain file names only.
/// </summary>
public sealed class ToolProcessProgramTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("say.wav", true)]
    [InlineData("segment-01_a.mp4", true)]
    [InlineData("../x", false)]
    [InlineData("a/b", false)]
    [InlineData("a\\b", false)]
    [InlineData("..", false)]
    [InlineData(".", false)]
    [InlineData(" ", false)]
    [InlineData("a b", false)]
    [InlineData("x;rm", false)]
    [InlineData("CON", false)]
    [InlineData("nul.txt", false)]
    [InlineData("Com1.mp4", false)]
    [InlineData(".hidden", false)]
    [InlineData("name.", false)]
    [InlineData("console.mp4", true)]
    public void IsPlainName_Name_AllowsOnlyPlainNames(string name, bool plain) => Assert.Equal(plain, ToolProcess.IsPlainName(name));

    [Fact]
    public void IsPlainName_TooLong_IsNotPlain() => Assert.False(ToolProcess.IsPlainName(new string('a', 65)));

    [Fact]
    public void ProgramCommandLine_WithAndWithoutIsolation_PutsTheProgramFirst()
    {
        var start = new ProgramStart("ffmpeg", ["-i", "in.wav"], TimeSpan.FromSeconds(5), null, null);

        Assert.Equal(["ffmpeg", "-i", "in.wav"], ToolProcess.ProgramCommandLine(start));
        var isolated = ToolProcess.ProgramCommandLine(start with { IsolationCommand = "cut" });
        Assert.Equal("cut", isolated[0]);
        Assert.Equal(["ffmpeg", "-i", "in.wav"], isolated.TakeLast(3));
    }

    [Theory]
    [InlineData("../in.txt", "out.txt")]
    [InlineData("in.txt", "/etc/passwd")]
    public async Task RunProgramAsync_FileNameThatIsntPlain_IsRefused(string input, string output)
    {
        var start = new ProgramStart("x", [], TimeSpan.FromSeconds(5), null, null)
        {
            InputFiles = new Dictionary<string, ReadOnlyMemory<byte>> { [input] = new byte[1] },
            OutputFiles = [output],
        };

        await Assert.ThrowsAsync<ArgumentException>(() => ToolProcess.RunProgramAsync(start, Token));
    }

    [Fact]
    public async Task RunProgramAsync_Program_GetsItsInputsAndStdinAndGivesBackItsFiles()
    {
        using var program = new FakeProgram(
            "copy /y in.txt out.txt >nul\r\nfindstr \"^\" > stdin.txt\r\necho %1 %2",
            "cp in.txt out.txt\ncat > stdin.txt\necho \"$1 $2\"");
        var root = Directory.CreateTempSubdirectory("neurail-test-").FullName;
        try
        {
            var start = new ProgramStart(program.Path, ["-a", "b"], TimeSpan.FromSeconds(30), null, root)
            {
                InputFiles = new Dictionary<string, ReadOnlyMemory<byte>> { ["in.txt"] = "hello"u8.ToArray() },
                WriteInput = (stream, token) => stream.WriteAsync("piped\n"u8.ToArray(), token).AsTask(),
                OutputFiles = ["out.txt", "stdin.txt", "missing.txt"],
            };

            var result = await ToolProcess.RunProgramAsync(start, Token);

            Assert.True(result.Succeeded, result.Error);
            Assert.Equal("hello", Encoding.UTF8.GetString(result.Files["out.txt"]).Trim());
            Assert.Equal("piped", Encoding.UTF8.GetString(result.Files["stdin.txt"]).Trim());
            Assert.False(result.Files.ContainsKey("missing.txt"));
            Assert.Equal("-a b", Encoding.UTF8.GetString(result.Output).Trim());
            Assert.Empty(Directory.EnumerateFileSystemEntries(root));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task RunProgramAsync_OutputFileOverTheCap_IsTooLarge()
    {
        using var program = new FakeProgram("copy /y in.txt out.txt >nul", "cp in.txt out.txt");
        var start = new ProgramStart(program.Path, [], TimeSpan.FromSeconds(30), null, null)
        {
            InputFiles = new Dictionary<string, ReadOnlyMemory<byte>> { ["in.txt"] = new byte[100] },
            OutputFiles = ["out.txt"],
            MaxOutputFileBytes = 10,
        };

        var result = await ToolProcess.RunProgramAsync(start, Token);

        Assert.True(result.OutputTooLarge);
        Assert.False(result.Succeeded);
        Assert.Empty(result.Files);
    }

    [Fact]
    public async Task RunProgramAsync_FailingProgram_GivesItsExitCodeAndNoFiles()
    {
        using var program = new FakeProgram("echo made> out.txt\r\necho broken 1>&2\r\nexit /b 3", "echo made > out.txt\necho broken >&2\nexit 3");
        var start = new ProgramStart(program.Path, [], TimeSpan.FromSeconds(30), null, null) { OutputFiles = ["out.txt"] };

        var result = await ToolProcess.RunProgramAsync(start, Token);

        Assert.Equal(3, result.ExitCode);
        Assert.Contains("broken", result.Error, StringComparison.Ordinal);
        Assert.Empty(result.Files);
    }

    [Fact]
    public async Task RunProgramAsync_SlowProgram_IsStoppedAtItsTimeout()
    {
        using var program = new FakeProgram("ping -n 30 127.0.0.1 >nul", "sleep 30");
        var start = new ProgramStart(program.Path, [], TimeSpan.FromMilliseconds(500), null, null);

        var result = await ToolProcess.RunProgramAsync(start, Token);

        Assert.True(result.TimedOut);
        Assert.True(result.Duration < TimeSpan.FromSeconds(20));
    }
}
