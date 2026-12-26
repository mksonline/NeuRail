using NeuRail.Core.References;
using NeuRail.Web.Client.Editor;
using NeuRail.Web.Client.Editor.Properties;

namespace NeuRail.Web.Client.Tests.Editor;

/// <summary>The reference picker's sections (R1.50) and the words for ids.</summary>
public sealed class ReferenceGroupTests
{
    private static readonly WorkspaceNames Names = WorkspaceNames.Of(["tone", "Audience"], ["OpenAIKey"], ["Docs"]);

    [Fact]
    public void ForText_PlainField_OffersVariablesOnly()
    {
        var group = Assert.Single(ReferenceGroup.ForText(Names, sendsToServer: false));

        Assert.Equal(("Variables", ReferenceSyntax.Variable), (group.Title, group.Syntax));
        Assert.Equal(["Audience", "tone"], group.Names);
    }

    [Fact]
    public void ForText_FieldSentToAServer_OffersApiKeysToo()
    {
        var groups = ReferenceGroup.ForText(Names, sendsToServer: true);

        Assert.Equal(["Variables", "Credentials"], groups.Select(group => group.Title));
        Assert.Equal(["OpenAIKey"], groups[1].Names);
        Assert.Contains("Credentials page", ReferenceGroup.ForText(WorkspaceNames.Empty, sendsToServer: true)[1].Empty, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, "$var:A")]
    [InlineData("", "$var:A")]
    [InlineData("Hi ", "Hi $var:A")]
    [InlineData("Hi", "Hi $var:A")]
    public void Append_AddsASpaceWhenNeeded(string? text, string expected)
    {
        Assert.Equal(expected, ReferenceGroup.Append(text, "$var:A"));
    }

    [Theory]
    [InlineData("veryFormal", "Very formal")]
    [InlineData("list", "List")]
    [InlineData("MergeByName", "Merge by name")]
    [InlineData("", "")]
    public void Humanize_SplitsCamelCase(string id, string expected)
    {
        Assert.Equal(expected, Words.Humanize(id));
    }
}
