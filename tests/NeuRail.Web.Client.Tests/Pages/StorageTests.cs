using Bunit;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Pages;
using NeuRail.Web.Client.Tests.TestDoubles;

namespace NeuRail.Web.Client.Tests.Pages;

/// <summary>Settings → Storage (DEC-092): kept artifacts by project, widget and kind, and Clear cache per project.</summary>
public sealed class StorageTests : ClientTestContext
{
    private static readonly Guid Reports = Guid.NewGuid();

    [Fact]
    public void Render_Nothing_SaysNothingIsKept()
    {
        var cut = Render<Storage>();

        cut.WaitForAssertion(() => Assert.Contains("Nothing is kept yet", cut.Find("#storage-empty").TextContent, StringComparison.Ordinal));
        Assert.Contains("0 B of 10 GB used", cut.Find("#usage-total").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Render_Items_GroupsByProjectWithWidgetAndKind()
    {
        Keep();

        var cut = Render<Storage>();

        cut.WaitForAssertion(() => Assert.Single(cut.FindAll("section.storage-project")));
        var project = cut.Find("section.storage-project");
        Assert.Contains("Reports", project.TextContent, StringComparison.Ordinal);
        Assert.Contains("Extract", project.TextContent, StringComparison.Ordinal);
        Assert.Contains("inferences / facts", project.TextContent, StringComparison.Ordinal);
        Assert.Contains("renders / preview", project.TextContent, StringComparison.Ordinal);
        Assert.Contains("3 MB", project.TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void ClearRenders_ClearsOnlyRendersAndSaysWhat()
    {
        Keep();
        var cut = Render<Storage>();
        cut.WaitForAssertion(() => cut.Find(".clear-renders"));

        cut.On(".clear-renders", each => each.Click());

        cut.WaitForAssertion(() => Assert.Contains($"ClearArtifacts {Reports}|True", Api.Calls));
        cut.WaitForAssertion(() => Assert.Contains("Cleared 2 artifacts (1 MB)", cut.Find("#cleared").TextContent, StringComparison.Ordinal));
        Assert.DoesNotContain("renders / preview", cut.Find("section.storage-project").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void ClearEverything_ClearsTheProject()
    {
        Keep();
        var cut = Render<Storage>();
        cut.WaitForAssertion(() => cut.Find(".clear-all"));

        cut.On(".clear-all", each => each.Click());

        cut.WaitForAssertion(() => Assert.Contains($"ClearArtifacts {Reports}|False", Api.Calls));
        cut.WaitForAssertion(() => cut.Find("#storage-empty"));
    }

    [Theory]
    [InlineData(512, "512 B")]
    [InlineData(2560, "2.5 KB")]
    [InlineData(3L * 1024 * 1024, "3 MB")]
    [InlineData(10L * 1024 * 1024 * 1024, "10 GB")]
    public void ReadableSize_ReadsAsPeopleRead(long bytes, string expected) => Assert.Equal(expected, Storage.ReadableSize(bytes));

    private void Keep()
    {
        Api.StorageItems.Add(new StorageUsageItemDto(Reports, "Reports", "main", "extract", "Extract", "inferences", "facts", 3, 2L * 1024 * 1024));
        Api.StorageItems.Add(new StorageUsageItemDto(Reports, "Reports", "main", "chart", "Chart", "renders", "preview", 2, 1L * 1024 * 1024));
    }
}
