using System.Net;
using System.Text.RegularExpressions;

namespace NeuRail.Web.Tests.Hosting;

/// <summary>
/// The site stylesheet styles only the static account pages: page-wide rules leave the background and text colours to
/// the MudBlazor theme, so the dark theme isn't painted over (owner decision Q10).
/// </summary>
public sealed partial class AppStyleTests : IAsyncLifetime
{
    private readonly NeuRailAppFactory _factory = new();

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task AppCss_PageWideRule_LeavesTheColoursToTheTheme()
    {
        var response = await _factory.CreateClient().GetAsync(new Uri("/app.css", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var css = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var pageRule = PageRule().Match(css);
        Assert.True(pageRule.Success, "app.css has no html, body rule.");
        Assert.DoesNotContain("background", pageRule.Groups[1].Value, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("color", pageRule.Groups[1].Value, StringComparison.OrdinalIgnoreCase);
    }

    [GeneratedRegex(@"html,\s*body\s*\{([^}]*)\}")]
    private static partial Regex PageRule();
}
