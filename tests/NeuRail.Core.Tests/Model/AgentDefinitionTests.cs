using System.Text.Json;
using NeuRail.Core.Model;
using NeuRail.Core.Serialization;
using NeuRail.Core.Widgets;

namespace NeuRail.Core.Tests.Model;

/// <summary>An agent of a project (R10.6, DEC-172): what it may hold, its defaults, and how a project names its agents.</summary>
public sealed class AgentDefinitionTests
{
    private static AgentDefinition Analyst => new() { Name = "Analyst", Assistant = "Local", Model = "qwen3:4b" };

    public static TheoryData<string, AgentDefinition, string> Problems => new()
    {
        { "no name", Analyst with { Name = " " }, "An agent's name has 1 to 100 characters" },
        { "name with a space after", Analyst with { Name = "Analyst " }, "with no space before or after" },
        { "name on two lines", Analyst with { Name = "A\nB" }, "on one line" },
        { "long name", Analyst with { Name = new string('a', 101) }, "1 to 100 characters" },
        { "long purpose", Analyst with { Purpose = new string('a', 501) }, "Keep what Analyst is for to 500 characters" },
        { "purpose on two lines", Analyst with { Purpose = "a\nb" }, "on one line" },
        { "long assistant", Analyst with { Assistant = new string('a', 101) }, "isn't a name an assistant can have" },
        { "long model", Analyst with { Model = new string('a', 201) }, "Keep the model of Analyst to 200 characters" },
        { "unknown role", Analyst with { Role = "wizard" }, "\"wizard\" isn't a role" },
        { "too many dials", Analyst with { RoleDials = Enumerable.Range(0, 21).ToDictionary(i => $"d{i}", _ => "1") }, "aren't dials of a role" },
        { "long dial level", Analyst with { RoleDials = new Dictionary<string, string> { ["harshness"] = new string('5', 11) } }, "aren't dials of a role" },
        { "long instructions", Analyst with { Instructions = new string('a', 20_001) }, "Keep the instructions of Analyst to 20,000 characters" },
        { "secret in instructions", Analyst with { Instructions = "Use the key sk-abcdefghijklmnopqrstuvwx." }, "look as if they hold a secret" },
        { "temperature too high", Analyst with { Temperature = 2.1 }, "goes from 0 to 2" },
        { "temperature not a number", Analyst with { Temperature = double.NaN }, "goes from 0 to 2" },
        { "too many tools", Analyst with { Tools = [.. Enumerable.Range(0, ToolRef.MaxPerWidget + 1).Select(i => $"t{i}")] }, "lists at most 20 tools" },
        { "tool without a name", Analyst with { Tools = ["find", " "] }, "has no name a tool can have" },
        { "tool twice", Analyst with { Tools = ["find", "FIND"] }, "lists a tool twice" },
        { "no reply", Analyst with { MaxOutputTokens = 0 }, "at least 1 token" },
        { "no steps", Analyst with { MaxSteps = 0 }, "from 1 to 50 steps" },
        { "too many steps", Analyst with { MaxSteps = 51 }, "from 1 to 50 steps" },
        { "too few tokens", Analyst with { MaxTokens = 999 }, "from 1,000 to 10,000,000 tokens" },
    };

    [Theory]
    [MemberData(nameof(Problems))]
    public void Problem_SomethingWrong_SaysWhat(string what, AgentDefinition agent, string expected)
    {
        Assert.Contains(expected, agent.Problem(), StringComparison.Ordinal);
        Assert.False(string.IsNullOrEmpty(what));
    }

    [Fact]
    public void Problem_EverySettingAtItsLimit_IsFine()
    {
        var agent = new AgentDefinition
        {
            Name = new string('a', AgentDefinition.MaxNameLength),
            Purpose = new string('p', AgentDefinition.MaxPurposeLength),
            Assistant = "Local",
            Model = new string('m', AgentDefinition.MaxModelLength),
            Role = "critic",
            RoleDials = new Dictionary<string, string> { ["harshness"] = "5" },
            Instructions = new string('i', AgentDefinition.MaxInstructionsLength),
            Temperature = 2,
            Tools = ["find_order", "add_note"],
            MaxOutputTokens = 1,
            MaxSteps = AgentDefinition.MostSteps,
            MaxTokens = AgentDefinition.MostTokens,
            AskBeforeEveryCall = true,
        };

        Assert.Null(agent.Problem());
        Assert.Null(new AgentDefinition { Name = "Bare" }.Problem());
    }

    [Theory]
    [MemberData(nameof(Problems))]
    public void Fitted_SomethingWrong_GivesAnAgentWithNothingWrong(string what, AgentDefinition agent, string expected)
    {
        var fitted = agent.Fitted();

        Assert.Null(fitted.Problem());
        Assert.NotSame(agent, fitted);
        Assert.False(string.IsNullOrEmpty(what + expected));
    }

    [Fact]
    public void Fitted_NothingWrong_IsTheAgentItself()
    {
        var agent = Analyst with { Role = "critic", RoleDials = new Dictionary<string, string> { ["harshness"] = "4" }, Tools = ["find"], Temperature = 0.2 };

        Assert.Same(agent, agent.Fitted());
    }

    [Fact]
    public void Fitted_SettingsOutOfRange_KeepsWhatItCanAndLeavesOutWhatItCant()
    {
        var wild = new AgentDefinition
        {
            Name = "  ",
            Purpose = " Reads\nnumbers " + new string('p', 600),
            Assistant = "Lo\ncal",
            Model = new string('m', 201),
            Role = "wizard",
            RoleDials = new Dictionary<string, string> { ["harshness"] = "4" },
            Instructions = new string('i', 20_050),
            Temperature = -1,
            Tools = ["find", "FIND", " ", "note"],
            MaxOutputTokens = 0,
            MaxSteps = 99,
            MaxTokens = 5,
        };

        var fitted = wild.Fitted();

        Assert.Null(fitted.Problem());
        Assert.Equal(("Agent", null, null, null, null), (fitted.Name, fitted.Assistant, fitted.Model, fitted.Role, fitted.RoleDials));
        Assert.StartsWith("Reads numbers ppp", fitted.Purpose, StringComparison.Ordinal);
        Assert.Equal((AgentDefinition.MaxPurposeLength, AgentDefinition.MaxInstructionsLength), (fitted.Purpose!.Length, fitted.Instructions!.Length));
        Assert.Equal((0d, null, AgentDefinition.MostSteps, AgentDefinition.FewestTokens), (fitted.Temperature, fitted.MaxOutputTokens, fitted.MaxSteps, fitted.MaxTokens));
        Assert.Equal(["find", "note"], fitted.Tools);
        Assert.Null((wild with { Temperature = double.NaN, Tools = [" "], Purpose = "\n" }).Fitted() is { Temperature: null, Tools: null, Purpose: null } ? null : "kept");
    }

    [Fact]
    public void Budget_Unset_IsTheDefaultOfTheDecision()
    {
        var bare = new AgentDefinition { Name = "Bare" };

        Assert.Equal((AgentDefinition.DefaultSteps, AgentDefinition.DefaultTokens, false), (bare.Steps, bare.Tokens, bare.HasTools));
        Assert.Equal((3, 2000, true), ((bare with { MaxSteps = 3 }).Steps, (bare with { MaxTokens = 2000 }).Tokens, (bare with { Tools = ["find"] }).HasTools));
        Assert.False((bare with { Tools = [] }).HasTools);
        Assert.Equal("Bare", bare.ToString());
    }

    [Fact]
    public void Json_AgentWithEverySetting_RoundTripsAndLeavesUnsetOnesOut()
    {
        var agent = Analyst with { Purpose = "Reads the numbers", Role = "critic", RoleDials = new Dictionary<string, string> { ["harshness"] = "4" }, Tools = ["totals"], MaxSteps = 5, AskBeforeEveryCall = true };

        var json = JsonSerializer.Serialize(agent, NeuRailJsonContext.Default.AgentDefinition);
        var back = JsonSerializer.Deserialize(json, NeuRailJsonContext.Default.AgentDefinition)!;

        Assert.Equal(json, JsonSerializer.Serialize(back, NeuRailJsonContext.Default.AgentDefinition));
        Assert.True(back.SameWorkAs(agent));
        Assert.Contains("\"askBeforeEveryCall\": true", json, StringComparison.Ordinal);
        var bare = JsonSerializer.Serialize(new AgentDefinition { Name = "Bare" }, NeuRailJsonContext.Default.AgentDefinition);
        Assert.Equal("{\n  \"name\": \"Bare\"\n}", bare.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void SameWorkAs_OnlyTheNameDiffers_IsTheSameWork()
    {
        var one = Analyst with { Tools = ["find", "note"], RoleDials = new Dictionary<string, string> { ["a"] = "1", ["b"] = "2" }, Role = "critic" };
        var other = one with { Name = "Other", Assistant = "LOCAL", Tools = ["FIND", "note"], RoleDials = new Dictionary<string, string> { ["b"] = "2", ["a"] = "1" }, MaxSteps = AgentDefinition.DefaultSteps, Purpose = " " };

        Assert.True(one.SameWorkAs(other));
        Assert.False(one.SameWorkAs(other with { Model = "other" }));
        Assert.False(one.SameWorkAs(other with { Tools = ["note", "find"] }));
        Assert.False(one.SameWorkAs(other with { Instructions = "Be brief." }));
        Assert.False(one.SameWorkAs(other with { Temperature = 0.2 }));
        Assert.False(one.SameWorkAs(other with { MaxTokens = 2000 }));
        Assert.False(one.SameWorkAs(other with { AskBeforeEveryCall = true }));
        Assert.False(one.SameWorkAs(other with { RoleDials = null }));
    }

    [Fact]
    public void ProblemOf_TooManyOrANameTwice_SaysWhich()
    {
        Assert.Null(AgentDefinition.ProblemOf([Analyst, Analyst with { Name = "Critic" }]));
        Assert.Equal("The project has two agents named Analyst.", AgentDefinition.ProblemOf([Analyst, Analyst with { Name = "analyst" }]));
        Assert.Equal(
            "A project holds at most 200 agents.",
            AgentDefinition.ProblemOf([.. Enumerable.Range(0, AgentDefinition.MaxPerProject + 1).Select(i => Analyst with { Name = $"A{i}" })]));
    }

    [Fact]
    public void Find_ByName_IgnoresCase()
    {
        IReadOnlyList<AgentDefinition> agents = [Analyst];

        Assert.Same(agents[0], AgentDefinition.Find(agents, "ANALYST"));
        Assert.Null(AgentDefinition.Find(agents, "Critic"));
        Assert.Null(AgentDefinition.Find(agents, " "));
        Assert.Null(AgentDefinition.Find(null, "Analyst"));
    }

    [Theory]
    [InlineData("Critic", "Critic")]
    [InlineData("analyst", "analyst 2")]
    [InlineData("  ", "Agent")]
    [InlineData("Two\nlines", "Twolines")]
    public void FreeName_TakenOrOdd_GivesANameOfItsOwn(string wanted, string expected)
    {
        Assert.Equal(expected, AgentDefinition.FreeName([Analyst], wanted));
    }

    [Fact]
    public void FreeName_LongNameThatIsTaken_StaysWithinTheLimit()
    {
        var name = new string('a', AgentDefinition.MaxNameLength + 20);
        var first = AgentDefinition.FreeName(null, name);

        var second = AgentDefinition.FreeName([Analyst with { Name = first }], name);

        Assert.Equal(AgentDefinition.MaxNameLength, first.Length);
        Assert.Equal((AgentDefinition.MaxNameLength, true), (second.Length, second.EndsWith(" 2", StringComparison.Ordinal)));
    }

    [Fact]
    public void AgentRef_EmptyOrNot_SaysSo()
    {
        Assert.True(default(AgentRef).IsEmpty);
        Assert.True(new AgentRef(" ").IsEmpty);
        Assert.Equal((false, "Analyst", string.Empty), (new AgentRef("Analyst").IsEmpty, new AgentRef("Analyst").ToString(), default(AgentRef).ToString()));
    }
}
