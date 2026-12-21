using Bunit;
using NeuRail.Web.Client.Components;
using NeuRail.Web.Client.Tests.TestDoubles;
using MudBlazor;
using MudBlazor.Extensions;

namespace NeuRail.Web.Client.Tests.Components;

/// <summary>A Configuration allow list (R1.37): no list allows everything; a list allows only what is ticked.</summary>
public sealed class ConfigurationAllowListTests : ClientTestContext
{
    [Fact]
    public async Task Limit_TurnedOn_StartsWithEveryName()
    {
        IReadOnlyList<string>? allowed = ["unset"];
        var cut = RenderList(null, value => allowed = value);

        await cut.InvokeAsync(() => cut.FindComponent<MudSwitch<bool>>().Instance.ValueChanged.InvokeAsync(true));

        Assert.Equal(["OpenAI", "Local"], allowed!);
    }

    [Fact]
    public async Task Limit_TurnedOff_AllowsEverything()
    {
        IReadOnlyList<string>? allowed = ["unset"];
        var cut = RenderList(["Local"], value => allowed = value);

        await cut.InvokeAsync(() => cut.FindComponent<MudSwitch<bool>>().Instance.ValueChanged.InvokeAsync(false));

        Assert.Null(allowed);
    }

    [Fact]
    public async Task Untick_AName_RemovesItInAnyCase()
    {
        IReadOnlyList<string>? allowed = null;
        var cut = RenderList(["local", "OpenAI"], value => allowed = value);

        var boxes = cut.FindComponents<MudCheckBox<bool>>();
        await cut.InvokeAsync(() => boxes.Single(box => box.Instance.Label == "Local").Instance.ValueChanged.InvokeAsync(false));

        Assert.Equal(["OpenAI"], allowed!);
    }

    [Fact]
    public void Render_AllowedNameNoLongerInTheWorkspace_IsStillListed()
    {
        var cut = RenderList(["Gone"], _ => { });

        Assert.Equal(["Gone", "Local", "OpenAI"], cut.FindComponents<MudCheckBox<bool>>().Select(box => box.Instance.Label));
        Assert.True(cut.FindComponents<MudCheckBox<bool>>()[0].Instance.GetState(box => box.Value));
    }

    private IRenderedComponent<ConfigurationAllowList> RenderList(IReadOnlyList<string>? allowed, Action<IReadOnlyList<string>?> changed)
    {
        Render<MudPopoverProvider>();
        return Render<ConfigurationAllowList>(parameters => parameters
            .Add(p => p.Title, "Credentials")
            .Add(p => p.Names, ["OpenAI", "Local"])
            .Add(p => p.Allowed, allowed)
            .Add(p => p.AllowedChanged, changed));
    }
}
