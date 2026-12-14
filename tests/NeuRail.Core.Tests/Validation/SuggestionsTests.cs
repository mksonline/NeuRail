using NeuRail.Core.Validation;

namespace NeuRail.Core.Tests.Validation;

public sealed class SuggestionsTests
{
    private static readonly string[] TypeIds =
        ["flowchemy.text-input", "flowchemy.prompt-template", "flowchemy.llm-chat", "flowchemy.text-output"];

    [Theory]
    [InlineData("flowchemy.promt-template", "flowchemy.prompt-template")]
    [InlineData("FLOWCHEMY.LLM-CHAT", "flowchemy.llm-chat")]
    [InlineData("flowchemy.text-outptu", "flowchemy.text-output")]
    public void Closest_Misspelling_SuggestsTheIntendedValue(string value, string expected)
    {
        Assert.Equal(expected, Suggestions.Closest(value, TypeIds));
    }

    [Theory]
    [InlineData("flowchemy.chart")]
    [InlineData("acme.pdf-loader-with-ocr-and-tables-and-more")]
    [InlineData("x")]
    public void Closest_NothingClose_ReturnsNull(string value)
    {
        Assert.Null(Suggestions.Closest(value, TypeIds));
    }

    [Fact]
    public void Closest_ShortValue_AllowsOneEdit()
    {
        Assert.Equal("top", Suggestions.Closest("tip", ["top", "bottom"]));
        Assert.Null(Suggestions.Closest("tap", ["toe"]));
    }

    [Fact]
    public void Closest_SwappedNeighbours_CountAsOneEdit()
    {
        Assert.Equal("value", Suggestions.Closest("valeu", ["title", "value"]));
        Assert.Equal("temperature", Suggestions.Closest("tmeperature", ["model", "temperature"]));
    }

    [Fact]
    public void Closest_Tie_PrefersTheEarlierCandidate()
    {
        Assert.Equal("cat", Suggestions.Closest("bat", ["cat", "hat"]));
    }

    [Fact]
    public void Closest_NoCandidates_ReturnsNull()
    {
        Assert.Null(Suggestions.Closest("anything", []));
    }

    [Fact]
    public void Closest_NullArguments_Throw()
    {
        Assert.Throws<ArgumentNullException>(() => Suggestions.Closest(null!, TypeIds));
        Assert.Throws<ArgumentNullException>(() => Suggestions.Closest("a", null!));
    }
}
