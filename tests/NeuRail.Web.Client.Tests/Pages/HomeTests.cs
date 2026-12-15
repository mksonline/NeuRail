using NeuRail.Web.Client.Pages;
using NeuRail.Web.Client.Tests.TestDoubles;

namespace NeuRail.Web.Client.Tests.Pages;

/// <summary>The root address leads to the Projects page, the landing page, without a history entry of its own.</summary>
public sealed class HomeTests : ClientTestContext
{
    [Fact]
    public void Render_Root_ReplacesTheAddressWithTheProjectsPage()
    {
        Render<Home>();

        var navigation = Assert.Single(Navigation.History);
        Assert.EndsWith("projects", navigation.Uri, StringComparison.Ordinal);
        Assert.True(navigation.Options.ReplaceHistoryEntry);
    }
}
