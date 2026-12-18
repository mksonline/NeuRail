using NeuRail.Core.Services;
using NeuRail.Core.Variables;

namespace NeuRail.Core.Tests.Services;

/// <summary>Start's run-input declarations and the values a run gives them (R2.18, DEC-074).</summary>
public sealed class RunInputTests
{
    [Theory]
    [InlineData("margin", "number, required = 0.08", VariableType.Number, true, "0.08")]
    [InlineData("who", "text", VariableType.Text, false, null)]
    [InlineData("ok", "Yes/No, optional = true", VariableType.YesNo, false, "true")]
    [InlineData("note", "text = a, b", VariableType.Text, false, "a, b")]
    public void TryParse_ValidSpec_ReadsTypeRequiredAndDefault(string name, string spec, VariableType type, bool required, string? defaultValue)
    {
        Assert.True(RunInput.TryParse(name, spec, out var input, out var problem), problem);

        Assert.Equal(new RunInput(name, type, required, defaultValue), input);
    }

    [Theory]
    [InlineData("1bad", "text")]
    [InlineData("margin", "colour")]
    [InlineData("margin", "number, maybe")]
    [InlineData("margin", "number = lots")]
    [InlineData("who", "text = $var:Secret")]
    [InlineData("ok", "yes/no = perhaps")]
    public void TryParse_BadSpec_GivesAProblem(string name, string spec)
    {
        Assert.False(RunInput.TryParse(name, spec, out var input, out var problem));

        Assert.Null(input);
        Assert.False(string.IsNullOrWhiteSpace(problem));
    }

    [Theory]
    [InlineData(VariableType.Number, "0.10", true)]
    [InlineData(VariableType.Number, "-3", true)]
    [InlineData(VariableType.Number, "1,5", false)]
    [InlineData(VariableType.Number, "NaN", false)]
    [InlineData(VariableType.Number, "Infinity", false)]
    [InlineData(VariableType.YesNo, "false", true)]
    [InlineData(VariableType.YesNo, "maybe", false)]
    [InlineData(VariableType.Text, "plain words", true)]
    [InlineData(VariableType.Text, "send $api:Key", false)]
    public void Check_Value_AcceptsOnlyItsType(VariableType type, string value, bool ok)
    {
        var input = new RunInput("x", type, Required: false, Default: null);

        Assert.Equal(ok, input.Check(value) is null);
    }

    [Fact]
    public void Check_TooLong_IsRefused()
    {
        var input = new RunInput("x", VariableType.Text, Required: false, Default: null);

        Assert.NotNull(input.Check(new string('a', RunInput.MaxValueLength + 1)));
    }
}
