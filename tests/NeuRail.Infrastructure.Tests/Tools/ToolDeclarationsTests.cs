using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Tools;

namespace NeuRail.Infrastructure.Tests.Tools;

/// <summary>A tool's declarations are checked, stored and hashed so any change to what it runs asks again (DEC-033).</summary>
public sealed class ToolDeclarationsTests
{
    [Fact]
    public void CheckPorts_NamedInputRule_AcceptsAndRefuses()
    {
        Assert.Null(ToolDeclarations.CheckPorts([new ToolPort("text", null), new ToolPort("maxWords", "A number")], "input"));
        Assert.Contains("lowercase letter", ToolDeclarations.CheckPorts([new ToolPort("Text", null)], "input"), StringComparison.Ordinal);
        Assert.Contains("lowercase letter", ToolDeclarations.CheckPorts([new ToolPort("my_text", null)], "input"), StringComparison.Ordinal);
        Assert.Contains("Two inputs", ToolDeclarations.CheckPorts([new ToolPort("text", null), new ToolPort("text", null)], "input"), StringComparison.Ordinal);
        Assert.Contains("200 characters", ToolDeclarations.CheckPorts([new ToolPort("text", new string('x', 201))], "output"), StringComparison.Ordinal);
        Assert.Contains("at most 20", ToolDeclarations.CheckPorts([.. Enumerable.Range(0, 21).Select(i => new ToolPort($"p{i}", null))], "output"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("PATH")]
    [InlineData("PYTHONPATH")]
    [InlineData("LD_PRELOAD")]
    [InlineData("DYLD_INSERT_LIBRARIES")]
    [InlineData("PSModulePath")]
    [InlineData("HTTPS_PROXY")]
    [InlineData("openai_key")]
    [InlineData("1KEY")]
    public void CheckEnvironment_VariableThatChangesTheInterpreterOrIsNoName_IsRefused(string variable) =>
        Assert.NotNull(ToolDeclarations.CheckEnvironment(new Dictionary<string, string> { [variable] = "OpenAIKey" }));

    [Fact]
    public void CheckEnvironment_KeyNames_FollowTheReferenceRule()
    {
        Assert.Null(ToolDeclarations.CheckEnvironment(new Dictionary<string, string> { ["OPENAI_KEY"] = "OpenAIKey" }));
        Assert.Contains("isn't an API key name", ToolDeclarations.CheckEnvironment(new Dictionary<string, string> { ["OPENAI_KEY"] = "$api:OpenAIKey" }), StringComparison.Ordinal);
    }

    [Fact]
    public void ReadWrite_Declarations_RoundTripAndToleranceForBrokenJson()
    {
        var ports = new[] { new ToolPort("text", "The text") };
        Assert.Equal(ports, ToolDeclarations.ReadPorts(ToolDeclarations.Write(ports)));
        Assert.Empty(ToolDeclarations.ReadPorts("not json"));
        var environment = new Dictionary<string, string> { ["B"] = "Two", ["A"] = "One" };
        Assert.Equal("{\"A\":\"One\",\"B\":\"Two\"}", ToolDeclarations.Write(environment));
        Assert.Equal(environment, ToolDeclarations.ReadEnvironment(ToolDeclarations.Write(environment)));
        Assert.Empty(ToolDeclarations.ReadEnvironment("[]"));
    }

    [Fact]
    public void Hash_ChangesWithScriptLanguageNetworkAndEnvironment_NotWithDescription()
    {
        var tool = Tool();
        var hash = ToolDeclarations.Hash(tool);

        Assert.Equal(64, hash.Length);
        Assert.Equal(hash, ToolDeclarations.Hash(Tool(t => t.Description = "Other")));
        Assert.NotEqual(hash, ToolDeclarations.Hash(Tool(t => t.Script += " ")));
        Assert.NotEqual(hash, ToolDeclarations.Hash(Tool(t => t.Language = ToolLanguage.PowerShell)));
        Assert.NotEqual(hash, ToolDeclarations.Hash(Tool(t => t.AllowNetwork = true)));
        Assert.NotEqual(hash, ToolDeclarations.Hash(Tool(t => t.Environment = "{\"KEY\":\"Other\"}")));
    }

    // A hash that a project confirmed before "only reads" existed. If this fails, every confirmed tool asks again.
    [Fact]
    public void Hash_ToolThatMayChangeSomething_IsTheHashOfBeforeTheSetting() =>
        Assert.Equal("60BE800729696418EB2B6658BA376A5C89FBB2D5F8D3BA14D16B72AF446F6B08", ToolDeclarations.Hash(Tool()));

    [Fact]
    public void Hash_OnlyReads_AsksAgainWhenTurnedOn()
    {
        var hash = ToolDeclarations.Hash(Tool());
        var reads = ToolDeclarations.Hash(Tool(t => t.OnlyReads = true));

        Assert.NotEqual(hash, reads);
        Assert.NotEqual(reads, ToolDeclarations.Hash(Tool(t => (t.OnlyReads, t.Script) = (true, "print(2)"))));
    }

    internal static Tool Tool(Action<Tool>? change = null)
    {
        var tool = new Tool { Id = Guid.NewGuid(), Name = "Count", Language = ToolLanguage.Python, Script = "print(1)", Environment = "{\"KEY\":\"OpenAIKey\"}" };
        change?.Invoke(tool);
        return tool;
    }
}
