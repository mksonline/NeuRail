using NeuRail.Web.Client.Layout;

namespace NeuRail.Web.Client.Tests.Layout;

/// <summary>The app's sections in the order of the owner's design (Q10, Q11).</summary>
public sealed class AppSectionsTests
{
    [Fact]
    public void All_InTheDesignsOrder_EachWithItsPage()
    {
        Assert.Equal(
            ["Projects", "Executions", "Assistants", "Marketplace", "Tools", "Credentials", "Variables", "API Keys", "Document Stores", "Ontologies"],
            AppSections.All.Select(section => section.Title));
        Assert.All(AppSections.All, section => Assert.False(string.IsNullOrWhiteSpace(section.Icon)));
        var routes = typeof(AppSections).Assembly.GetTypes()
            .SelectMany(type => type.GetCustomAttributes(typeof(Microsoft.AspNetCore.Components.RouteAttribute), inherit: false))
            .Cast<Microsoft.AspNetCore.Components.RouteAttribute>()
            .Select(route => route.Template.Trim('/'))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.All(AppSections.All, section => Assert.Contains(section.Href, routes));
    }

    [Theory]
    [InlineData("tools", "Tools")]
    [InlineData("/api-keys", "API Keys")]
    [InlineData("Document-Stores?view=all", "Document Stores")]
    [InlineData("projects#top", "Projects")]
    public void Find_SectionAddress_IsTheSection(string path, string title)
    {
        Assert.Equal(title, AppSections.Find(path)?.Title);
    }

    [Theory]
    [InlineData("")]
    [InlineData("projects/123")]
    [InlineData("nothing")]
    public void Find_OtherAddress_IsNone(string path)
    {
        Assert.Null(AppSections.Find(path));
    }

    [Fact]
    public void Find_Null_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => AppSections.Find(null!));
    }
}
