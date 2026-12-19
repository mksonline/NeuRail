using Bunit;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Components;
using NeuRail.Web.Client.Tests.TestDoubles;
using MudBlazor;

namespace NeuRail.Web.Client.Tests.Components;

/// <summary>Widget icons by the names widgets declare, and the icon list on project tiles.</summary>
public sealed class WidgetIconsTests : ClientTestContext
{
    [Theory]
    [InlineData("TextFields", Icons.Material.Filled.TextFields)]
    [InlineData("Description", Icons.Material.Filled.Description)]
    [InlineData("Notes", Icons.Material.Filled.Notes)]
    [InlineData("SmartToy", Icons.Material.Filled.SmartToy)]
    [InlineData("Output", Icons.Material.Filled.Output)]
    public void Find_BuiltInWidgetIcon_IsTheMaterialIcon(string name, string expected)
    {
        Assert.Equal(expected, WidgetIcons.Find(name));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("NoSuchIcon")]
    [InlineData("smarttoy")]
    public void Find_MissingOrUnknown_IsTheFallback(string? name)
    {
        Assert.Equal(WidgetIcons.Fallback, WidgetIcons.Find(name));
    }

    [Fact]
    public void List_NoWidgets_SaysSo()
    {
        var cut = Render<WidgetIconList>(parameters => parameters.Add(list => list.Widgets, []));

        Assert.Equal("No widgets yet", cut.Find(".no-widgets").TextContent);
    }

    [Fact]
    public void List_FewWidgets_ShowsEachIconNamedInItsTooltip()
    {
        ProjectWidgetDto[] widgets = [new("flowchemy.text-input", "Text Input", "TextFields"), new("acme.mystery", "acme.mystery", null)];

        var cut = Render<WidgetIconList>(parameters => parameters.Add(list => list.Widgets, widgets));

        Assert.Equal(["Text Input", "acme.mystery"], cut.FindAll(".widget-icon svg title").Select(title => title.TextContent));
        Assert.Empty(cut.FindAll(".more-widgets"));
    }

    [Fact]
    public void List_MoreThanMax_ShowsMaxIconsAndTheRestAsACount()
    {
        var widgets = Enumerable.Range(1, 5).Select(i => new ProjectWidgetDto($"acme.w{i}", $"W{i}", null)).ToList();

        var cut = Render<WidgetIconList>(parameters => parameters.Add(list => list.Widgets, widgets).Add(list => list.Max, 3));

        Assert.Equal(3, cut.FindAll(".widget-icon").Count);
        Assert.Equal("+ 2 more", cut.Find(".more-widgets").TextContent);
    }
}
