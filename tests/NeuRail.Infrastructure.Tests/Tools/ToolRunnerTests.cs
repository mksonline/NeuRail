using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.ApiKeys;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Readiness;
using NeuRail.Infrastructure.Tools;
using NeuRail.Infrastructure.Vaults;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace NeuRail.Infrastructure.Tests.Tools;

/// <summary>
/// The tool runner's safeguards (Q14, DEC-033): off unless turned on, only confirmed tools as they are now, an
/// interpreter and network isolation (or the administrator's opt-out), API keys only through declared variables and
/// hidden in what comes back, and an audit entry per run without inputs or outputs.
/// </summary>
public sealed class ToolRunnerTests : IDisposable
{
    private const string Secret = "sk-live-0123456789";

    private readonly TestDatabase _database = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 11, 9, 0, 0, TimeSpan.Zero));
    private readonly ApiKeyVault _vault = new(new EphemeralDataProtectionProvider());
    private readonly ToolRunGate _gate = new();
    private readonly EnvironmentDetector _environment;
    private readonly Guid _workspace;

    public ToolRunnerTests()
    {
        _workspace = _database.AddWorkspace();
        _environment = new EnvironmentDetector(_time);
        Pin(python: true, isolation: true);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task RunAsync_ToolsOff_RefusesWithTheSetting()
    {
        AddTool();

        var result = await RunAsync(new ToolOptions { Enabled = false });

        Assert.False(result.Succeeded);
        Assert.Contains("turned off", result.Message, StringComparison.Ordinal);
        // Advice for the person at the canvas names no setting key (R4.14): it says who to ask; the key is in the docs.
        Assert.Equal("Ask an administrator to turn tools on.", result.Recommendation);
    }

    [Fact]
    public async Task RunAsync_UnknownTool_Refuses()
    {
        var result = await RunAsync(name: "Nope");

        Assert.Contains("doesn't exist", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunAsync_NotConfirmed_Refuses()
    {
        AddTool(confirm: false);

        var result = await RunAsync();

        Assert.Contains("isn't confirmed", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunAsync_ChangedSinceConfirmed_Refuses()
    {
        var tool = AddTool();
        await using (var db = _database.CreateContext(_workspace))
        {
            var row = await db.Tools.SingleAsync(Token);
            row.Script = "print('changed')";
            await db.SaveChangesAsync(Token);
        }

        var result = await RunAsync();

        Assert.Contains("isn't confirmed", result.Message, StringComparison.Ordinal);
        Assert.NotNull(tool);
    }

    [Fact]
    public async Task RunAsync_NoInterpreter_SaysWhatToInstall()
    {
        AddTool();
        Pin(python: false, isolation: true);

        var result = await RunAsync();

        Assert.Contains("needs Python 3", result.Message, StringComparison.Ordinal);
        Assert.Contains("Install Python", result.Recommendation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunAsync_NoIsolationAndNoOptOut_RefusesAToolWithoutNetwork()
    {
        AddTool();
        Pin(python: true, isolation: false);

        var result = await RunAsync();

        Assert.Contains("can't keep it off the network", result.Message, StringComparison.Ordinal);
        Assert.Contains("Ask an administrator to allow tools without network isolation", result.Recommendation, StringComparison.Ordinal);
        Assert.DoesNotContain("Flowchemy:", result.Recommendation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunAsync_MissingApiKey_Refuses()
    {
        AddTool(environment: "{\"OPENAI_KEY\":\"OpenAI\"}");

        var result = await RunAsync();

        Assert.Contains("uses the API key OpenAI, which doesn't exist", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunAsync_Python_PassesInputsAndKeysAndHidesKeysAndAudits()
    {
        var python = await ToolProcessTests.PythonAsync();
        Pin(python: true, isolation: false, pythonPath: python);
        AddKey();
        AddTool(
            script: "import json, os, sys\ninputs = json.load(sys.stdin)\nprint(str(len(inputs['text'].split())) + ' ' + os.environ['OPENAI_KEY'])",
            environment: "{\"OPENAI_KEY\":\"OpenAI\"}");

        var result = await RunAsync(new ToolOptions { Enabled = true, AllowWithoutNetworkIsolation = true }, inputs: new Dictionary<string, string> { ["text"] = "one two three" });

        Assert.True(result.Succeeded, result.Message);
        Assert.Equal($"3 {ToolRunner.Hidden}", result.Outputs["result"]);
        await using var db = _database.CreateContext(null);
        var audit = await db.AuditEvents.IgnoreQueryFilters().SingleAsync(row => row.Type == AuditEventTypes.ToolRun, Token);
        Assert.Contains("Count", audit.Subject, StringComparison.Ordinal);
        Assert.Contains("succeeded", audit.Subject, StringComparison.Ordinal);
        Assert.DoesNotContain("one two three", audit.Subject, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, audit.Subject, StringComparison.Ordinal);
    }

    [Fact]
    public void Outcome_SeveralOutputs_ReadsTheJsonObject()
    {
        var tool = ToolDeclarationsTests.Tool(t => t.Outputs = "[{\"name\":\"words\"},{\"name\":\"lines\"},{\"name\":\"extra\"}]");

        var result = ToolRunner.Outcome(tool, Ended("{\"words\": 3, \"LINES\": \"1\"}"), []);

        Assert.True(result.Succeeded);
        Assert.Equal(("3", "1", string.Empty), (result.Outputs["words"], result.Outputs["lines"], result.Outputs["extra"]));
    }

    [Fact]
    public void Outcome_SeveralOutputsWithoutJson_Fails()
    {
        var tool = ToolDeclarationsTests.Tool(t => t.Outputs = "[{\"name\":\"words\"},{\"name\":\"lines\"}]");

        var result = ToolRunner.Outcome(tool, Ended("3 1"), []);

        Assert.False(result.Succeeded);
        Assert.Contains("one JSON object", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Outcome_Failure_HidesKeysInTheError()
    {
        var result = ToolRunner.Outcome(ToolDeclarationsTests.Tool(), Ended(string.Empty) with { ExitCode = 2, Error = $"bad key {Secret}" }, [Secret]);

        Assert.Contains("exit code 2", result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, result.Message, StringComparison.Ordinal);
        Assert.Contains(ToolRunner.Hidden, result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Outcome_Limits_SayWhichOne()
    {
        var tool = ToolDeclarationsTests.Tool();

        Assert.Contains("longer than its limit", ToolRunner.Outcome(tool, Ended(string.Empty) with { TimedOut = true }, []).Message, StringComparison.Ordinal);
        Assert.Contains("printed more", ToolRunner.Outcome(tool, Ended(string.Empty) with { OutputTooLarge = true }, []).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Inputs_UnnamedValue_FillsTheFirstDeclaredInputWithout()
    {
        var declared = new[] { new ToolPort("text", null), new ToolPort("tone", null) };

        var values = ToolRunner.Inputs(declared, new Dictionary<string, string> { ["TONE"] = "warm", [string.Empty] = "hello", ["other"] = "dropped" });

        Assert.Equal(new Dictionary<string, string> { ["text"] = "hello", ["tone"] = "warm" }, values);
    }

    private static ToolProcessResult Ended(string output) => new(0, output, string.Empty, false, false, TimeSpan.FromSeconds(1));

    private void Pin(bool python, bool isolation, string pythonPath = "python3")
    {
        ComponentStatus Status(string id, bool found, string? path) =>
            new(EnvironmentDetector.Components.Single(component => component.Id == id), found, found ? "3.12.6" : null, found ? id : null, found ? path : null);
        _environment.Pin(
        [
            Status(EnvironmentDetector.Python, python, pythonPath),
            Status(EnvironmentDetector.PowerShell, false, null),
            Status(EnvironmentDetector.NetworkIsolation, isolation, "isolate"),
        ]);
    }

    private Tool AddTool(bool confirm = true, string script = "print(1)", string environment = "{}")
    {
        using var db = _database.CreateContext(_workspace);
        var tool = new Tool
        {
            Id = Guid.NewGuid(),
            Name = "Count",
            Language = ToolLanguage.Python,
            Script = script,
            Inputs = "[{\"name\":\"text\"}]",
            Outputs = "[{\"name\":\"result\"}]",
            Environment = environment,
        };
        tool.ScriptHash = ToolDeclarations.Hash(tool);
        db.Tools.Add(tool);
        db.SaveChanges();
        if (confirm)
        {
            _gate.Allow(tool.Id, tool.ScriptHash);
        }

        return tool;
    }

    private void AddKey()
    {
        using var db = _database.CreateContext(_workspace);
        db.ApiKeys.Add(new ApiKey { Id = Guid.NewGuid(), Name = "OpenAI", ProtectedValue = _vault.Protect(Secret), Hosts = "api.openai.com" });
        db.SaveChanges();
    }

    private async Task<ToolRunResult> RunAsync(ToolOptions? options = null, string name = "Count", IReadOnlyDictionary<string, string>? inputs = null)
    {
        await using var db = _database.CreateContext(_workspace);
        var audit = new AuditLog(db, _time);
        var settings = Options.Create(options ?? new ToolOptions { Enabled = true });
        var runner = new ToolRunner(
            new ToolCatalog(db, _gate, _environment, settings), _environment, new ApiKeyUsage(db, _vault, audit, _time), audit, settings, NullLogger<ToolRunner>.Instance);
        return await runner.RunAsync(new ToolRunRequest(new ToolRef(name), inputs ?? new Dictionary<string, string>(), new RunInfo("run-1", _workspace.ToString(), "tool")), Token);
    }
}
