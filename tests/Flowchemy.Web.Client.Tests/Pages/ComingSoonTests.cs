using Bunit;
using Flowchemy.Web.Client.Layout;
using Flowchemy.Web.Client.Pages;
using Flowchemy.Web.Client.Tests.TestDoubles;

namespace Flowchemy.Web.Client.Tests.Pages;

/// <summary>The sections a later milestone builds (Q11) say what they will do and when, so the navigation is complete.</summary>
public sealed class ComingSoonTests : ClientTestContext
{
    public static TheoryData<string> LaterSections => new(AppSections.All.Where(section => section.Milestone is not null).Select(section => section.Href));

    [Theory]
    [MemberData(nameof(LaterSections))]
    public void Render_LaterSection_SaysWhatItWillDoAndWhen(string href)
    {
        var section = AppSections.Find(href)!;
        Navigation.NavigateTo(href);

        var cut = Render<ComingSoon>();

        Assert.Equal(section.Title, cut.Find("h1#title").TextContent);
        Assert.Equal(section.Description, cut.Find("#description").TextContent);
        Assert.Contains($"milestone {section.Milestone} of Iteration 1", cut.Find("#milestone").TextContent, StringComparison.Ordinal);
        Assert.Equal("projects", cut.Find("#to-projects").GetAttribute("href"));
    }

    [Fact]
    public void Navigate_ToAnotherLaterSection_ShowsItAndFocusesItsTitle()
    {
        Navigation.NavigateTo("executions");
        var cut = Render<ComingSoon>();
        var title = cut.Find("h1#title").GetAttribute("blazor:elementreference");

        Navigation.NavigateTo("marketplace");

        cut.WaitForAssertion(() => Assert.Equal("Marketplace", cut.Find("h1#title").TextContent));
        Assert.Contains("milestone M9 of Iteration 1", cut.Find("#milestone").TextContent, StringComparison.Ordinal);
        var focused = Assert.IsType<Microsoft.AspNetCore.Components.ElementReference>(JSInterop.VerifyFocusAsyncInvoke().Arguments[0]);
        Assert.False(string.IsNullOrEmpty(title));
        Assert.Equal(title, focused.Id);
    }

    [Theory]
    [InlineData("executions?view=all")]
    [InlineData("projects")]
    [InlineData("projects/elsewhere")]
    public void Navigate_ToTheSameSectionOrAnotherPage_KeepsThePageAsItIs(string address)
    {
        Navigation.NavigateTo("executions");
        var cut = Render<ComingSoon>();

        Navigation.NavigateTo(address);

        Assert.Equal("Executions", cut.Find("h1#title").TextContent);
        Assert.Empty(JSInterop.Invocations);
    }

    [Fact]
    public void Dispose_Page_StopsFollowingTheAddress()
    {
        Navigation.NavigateTo("executions");
        var cut = Render<ComingSoon>();

        cut.Instance.Dispose();
        Navigation.NavigateTo("marketplace");

        Assert.Equal("Executions", cut.Find("h1#title").TextContent);
    }

    [Fact]
    public void Render_AddressOfNoSection_ShowsNothing()
    {
        Navigation.NavigateTo("projects/elsewhere");

        var cut = Render<ComingSoon>();

        Assert.Empty(cut.FindAll("h1"));
    }

    [Fact]
    public void Sections_EveryLaterOne_HasAPage()
    {
        var routes = typeof(ComingSoon).GetCustomAttributes(typeof(Microsoft.AspNetCore.Components.RouteAttribute), inherit: false)
            .Cast<Microsoft.AspNetCore.Components.RouteAttribute>().Select(route => route.Template.TrimStart('/'));

        Assert.Equal(LaterSections.Select(row => row.Data).Order(), routes.Order());
        Assert.Equal(2, routes.Count());
    }
}
