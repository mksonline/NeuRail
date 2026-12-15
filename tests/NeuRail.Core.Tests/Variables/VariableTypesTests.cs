using NeuRail.Core.Variables;

namespace NeuRail.Core.Tests.Variables;

/// <summary>A variable's type is inferred from its value (owner decision Q18).</summary>
public sealed class VariableTypesTests
{
    [Theory]
    [InlineData("true", VariableType.YesNo)]
    [InlineData(" FALSE ", VariableType.YesNo)]
    [InlineData("42", VariableType.Number)]
    [InlineData("-3.5", VariableType.Number)]
    [InlineData("1e3", VariableType.Number)]
    [InlineData("3,5", VariableType.Text)]
    [InlineData("NaN", VariableType.Text)]
    [InlineData("Infinity", VariableType.Text)]
    [InlineData("yes", VariableType.Text)]
    [InlineData("", VariableType.Text)]
    [InlineData("World", VariableType.Text)]
    public void Infer_ValueGivesItsType(string value, VariableType expected)
    {
        Assert.Equal(expected, VariableTypes.Infer(value));
    }

    [Theory]
    [InlineData(VariableType.Text, "Text")]
    [InlineData(VariableType.Number, "Number")]
    [InlineData(VariableType.YesNo, "Yes/no")]
    public void Label_NamesTheType(VariableType type, string expected)
    {
        Assert.Equal(expected, VariableTypes.Label(type));
    }
}
