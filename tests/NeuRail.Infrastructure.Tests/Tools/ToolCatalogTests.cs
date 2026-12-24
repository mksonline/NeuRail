using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Readiness;
using NeuRail.Infrastructure.Tools;
using Microsoft.Extensions.Options;

namespace NeuRail.Infrastructure.Tests.Tools;

/// <summary>What a widget may learn about a tool (DEC-139): only of one the project confirmed, as it is now.</summary>
public sealed class ToolCatalogTests : IDisposable
{
    private readonly TestDatabase _database = new();
    private readonly ToolRunGate _gate = new();
    private readonly EnvironmentDetector _environment = new(TimeProvider.System);
    private readonly Guid _workspace;

    public ToolCatalogTests()
    {
        _workspace = _database.AddWorkspace();
        PinIsolation(true);
    }

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task DescribeAsync_ConfirmedTool_SaysWhatItIsForAndNothingOfItsScript()
    {
        Confirm(Add(tool => tool.OnlyReads = true));

        var tool = await DescribeAsync("Count");

        Assert.Equal(("Count", "Counts words", true), (tool.Name, tool.Description, tool.OnlyReads));
        Assert.Equal([new ToolInput("text", "The text"), new ToolInput("tone")], tool.Inputs);
        Assert.DoesNotContain("print", tool.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task DescribeAsync_ToolThatDoesntSay_CountsAsChangingSomething()
    {
        Confirm(Add());

        Assert.False((await DescribeAsync("Count")).OnlyReads);
    }

    [Fact]
    public async Task TakesWhatWasDescribed_InputsRenamedSince_IsFalseUntilItIsDescribedAgain()
    {
        // The inputs aren't part of the confirmed hash, and the runner would fill the new one with nothing.
        var tool = Add();
        Confirm(tool);
        using var db = _database.CreateContext(_workspace);
        var catalog = new ToolCatalog(db, _gate, _environment, Options.Create(new ToolOptions { Enabled = true }));
        Assert.True(catalog.TakesWhatWasDescribed(tool));
        await catalog.DescribeAsync(new ToolRef("Count"), TestContext.Current.CancellationToken);
        Assert.True(catalog.TakesWhatWasDescribed(tool));

        tool.Inputs = "[]";

        Assert.False(catalog.TakesWhatWasDescribed(tool));
    }

    // The rule of the Confidential guard: the permission, or a server that can't cut the network.
    [Theory]
    [InlineData(false, true, false)]
    [InlineData(true, true, true)]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    public async Task DescribeAsync_Network_CountsWhatTheServerCantPrevent(bool allowed, bool isolation, bool expected)
    {
        PinIsolation(isolation);
        Confirm(Add(tool => tool.AllowNetwork = allowed));

        Assert.Equal(expected, (await DescribeAsync("Count")).MayUseNetwork);
    }

    [Theory]
    [InlineData("off", "turned off")]
    [InlineData("missing", "doesn't exist")]
    [InlineData("unconfirmed", "isn't confirmed")]
    [InlineData("changed", "isn't confirmed")]
    [InlineData("only-reads-later", "isn't confirmed")]
    [InlineData("other-workspace", "doesn't exist")]
    public async Task DescribeAsync_ToolThatMayNotRun_IsRefused(string because, string expected)
    {
        var tool = Add(workspace: because == "other-workspace" ? _database.AddWorkspace() : null);
        if (because != "unconfirmed")
        {
            Confirm(tool);
        }

        if (because is "changed" or "only-reads-later")
        {
            using var db = _database.CreateContext(_workspace);
            var row = db.Tools.Single();
            row.Script = because == "changed" ? "print(2)" : row.Script;
            row.OnlyReads = because == "only-reads-later";
            db.SaveChanges();
        }

        var exception = await Assert.ThrowsAsync<WidgetException>(() => DescribeAsync(because == "missing" ? "Nope" : "Count", enabled: because != "off"));

        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    private void PinIsolation(bool found)
    {
        var component = EnvironmentDetector.Components.Single(each => each.Id == EnvironmentDetector.NetworkIsolation);
        _environment.Pin([new ComponentStatus(component, found, null, null, found ? "isolate" : null)]);
    }

    private void Confirm(Tool tool) => _gate.Allow(tool.Id, ToolDeclarations.Hash(tool));

    private Tool Add(Action<Tool>? change = null, Guid? workspace = null)
    {
        using var db = _database.CreateContext(workspace ?? _workspace);
        var tool = new Tool
        {
            Id = Guid.NewGuid(),
            Name = "Count",
            Description = "Counts words",
            Language = ToolLanguage.Python,
            Script = "print(1)",
            Inputs = """[{"name":"text","description":"The text"},{"name":"tone"}]""",
        };
        change?.Invoke(tool);
        tool.ScriptHash = ToolDeclarations.Hash(tool);
        db.Tools.Add(tool);
        db.SaveChanges();
        return tool;
    }

    private async Task<ToolDescription> DescribeAsync(string name, bool enabled = true)
    {
        await using var db = _database.CreateContext(_workspace);
        return await new ToolCatalog(db, _gate, _environment, Options.Create(new ToolOptions { Enabled = enabled })).DescribeAsync(new ToolRef(name), TestContext.Current.CancellationToken);
    }
}
