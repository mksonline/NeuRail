using System.Text.Json.Nodes;
using NeuRail.Core.Services;
using NeuRail.Core.Variables;

namespace NeuRail.Core.Tests.Variables;

/// <summary>The rows of Variables and a project's variables (R9.8, R9.9, R9.11).</summary>
public sealed class VariableRowTests
{
    [Fact]
    public void ToJson_LeavesOutWhatIsTheDefault_SoARowReadsWell()
    {
        VariableRow[] rows =
        [
            new("Region") { From = VariableSource.Project },
            new("Year") { From = VariableSource.Run, Type = VariableType.Number, Required = true, Value = "$var:DefaultYear" },
            new("Note") { Value = "Hello" },
        ];

        Assert.Equal(
            [
                """{"name":"Region","from":"project"}""",
                """{"name":"Year","type":"number","from":"run","required":true,"value":"$var:DefaultYear"}""",
                """{"name":"Note","value":"Hello"}""",
            ],
            rows.Select(row => row.ToJson().ToJsonString()));
        Assert.All(rows, row => Assert.Equal(row, Assert.Single(VariableRow.ReadAll(new JsonArray(row.ToJson())))));
    }

    // Someone who edits the file by hand writes a number as a number.
    [Fact]
    public void TryFromJson_NumberOrYesNoWithoutQuotes_IsRead()
    {
        Assert.True(VariableRow.TryFromJson(JsonNode.Parse("""{"name":"Year","type":"number","value":2026}"""), out var year));
        Assert.True(VariableRow.TryFromJson(JsonNode.Parse("""{"name":"Draft","type":"yesNo","value":true}"""), out var draft));

        Assert.Equal(("2026", "true"), (year!.Value, draft!.Value));
        Assert.Equal((null, null), (year.Problem(), draft.Problem()));
    }

    [Theory]
    [InlineData("""{"value":"x"}""")]
    [InlineData("""{"name":"A","type":"date"}""")]
    [InlineData("""{"name":"A","from":"cloud"}""")]
    [InlineData("""{"name":"A","required":"yes"}""")]
    [InlineData("""{"name":"A","value":["x"]}""")]
    [InlineData("""{"name":"A","secret":"x"}""")]
    [InlineData("\"A\"")]
    public void TryFromJson_NotARow_IsRefused(string json) =>
        Assert.False(VariableRow.TryFromJson(JsonNode.Parse(json), out _));

    public static TheoryData<VariableRow, string?> Checked => new()
    {
        { new("Note") { Value = "Hi" }, null },
        { new("Note"), "Note has no value." },
        { new("Note") { From = VariableSource.Run }, null },
        { new("My note") { Value = "Hi" }, "\"My note\" can't be a variable's name. Start with a letter or _, then use letters, digits or _ (at most 64 characters)." },
        { new("Year") { Type = VariableType.Number, Value = "soon" }, "The value of Year must be a number, written with a dot, such as 0.10." },
        { new("Year") { Type = VariableType.Number, Value = "$var:Default" }, null },
        { new("Draft") { Type = VariableType.YesNo, Value = "maybe" }, "The value of Draft must be true or false." },
        { new("Key") { Value = "$api:Key" }, "The value of Key contains $api:, which a variable can't hold." },
        { new("Note") { Value = "for $var:" }, "The value of Note has $var: without a name right after it." },
        { new("Region") { From = VariableSource.Project, Value = "ignored" }, null },
        { new("Note") { Value = new string('a', VariableTypes.MaxLength + 1) }, "The value of Note is longer than 4,000 characters. Choose Long text for more." },
        { new("Note") { Type = VariableType.LongText, Value = new string('a', VariableTypes.MaxLongLength) }, null },
        { new("Note") { Type = VariableType.LongText, Value = new string('a', VariableTypes.MaxLongLength + 1) }, "The value of Note is longer than 100,000 characters." },
    };

    [Theory]
    [MemberData(nameof(Checked))]
    public void Problem_OfARow_SaysWhatIsWrong(VariableRow row, string? problem) => Assert.Equal(problem, row.Problem());

    [Fact]
    public void AsRunInput_OnlyForARowThatIsAsked()
    {
        Assert.Equal(
            new RunInput("Year", VariableType.Number, true, "2026"),
            new VariableRow("Year") { From = VariableSource.Run, Type = VariableType.Number, Required = true, Value = "2026" }.AsRunInput());
        Assert.Null(new VariableRow("Note") { Value = "Hi" }.AsRunInput());
        Assert.Null(new VariableRow("My note") { From = VariableSource.Run }.AsRunInput());
    }

    [Theory]
    [InlineData("Region", "EMEA", null)]
    [InlineData("Region", "", null)]
    [InlineData("a region", "EMEA", "can't be a variable's name")]
    [InlineData("Region", "$var:Other", "contains $var:")]
    [InlineData("Region", "$api:Key", "contains $api:")]
    public void Problem_OfAProjectVariable_SaysWhatIsWrong(string name, string value, string? part)
    {
        var problem = new ProjectVariable(name, value).Problem();

        Assert.Equal(part is null, problem is null);
        Assert.Contains(part ?? string.Empty, problem ?? string.Empty, StringComparison.Ordinal);
    }

    // The project's file holds the value in clear, so the message names the variable and never the value.
    [Fact]
    public void Problem_OfAProjectVariableThatLooksLikeASecret_NamesItWithoutItsValue()
    {
        const string key = "sk-abcdefghijklmnopqrstuvwx";

        var problem = new ProjectVariable("Region", key).Problem();

        Assert.Contains("The value of Region looks like a secret.", problem, StringComparison.Ordinal);
        Assert.DoesNotContain(key, problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Password", "Hunter2!x", true)]
    [InlineData("ApiKey", "abc123def456ghi", true)]
    [InlineData("Password", "$x", false)]
    [InlineData("PasswordRule", "Hunter2!x", false)]
    [InlineData("Token", "EMEA", false)]
    public void HoldsSecret_AProjectVariableNamedAfterOne_CountsItsName(string name, string value, bool expected) =>
        Assert.Equal(expected, new ProjectVariable(name, value).HoldsSecret());

    [Fact]
    public void Problem_OfATypeThatIsntOne_IsRefused() =>
        Assert.Equal("Region has no type NeuRail knows.", new ProjectVariable("Region", "EMEA") { Type = (VariableType)7 }.Problem());

    [Fact]
    public void ProblemOf_TooManyTooLongOrTwice_IsRefused()
    {
        Assert.Null(ProjectVariable.ProblemOf([new("A", "1"), new("B", "2")]));
        Assert.Equal("The project has two variables named Region.", ProjectVariable.ProblemOf([new("Region", "1"), new("region", "2")]));
        Assert.Equal("A project holds at most 100 variables.", ProjectVariable.ProblemOf([.. Enumerable.Range(0, 101).Select(i => new ProjectVariable($"V{i}", "1"))]));
        Assert.StartsWith("The values of a project's variables", ProjectVariable.ProblemOf([.. Enumerable.Range(0, 11).Select(i => new ProjectVariable($"V{i}", new string('a', 100_000)))]), StringComparison.Ordinal);
    }
}
