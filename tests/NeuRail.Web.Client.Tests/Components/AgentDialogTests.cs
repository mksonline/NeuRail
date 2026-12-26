using Bunit;
using NeuRail.Core.Model;
using NeuRail.Core.Roles;
using NeuRail.Web.Client.Components;
using NeuRail.Web.Client.Tests.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;

namespace NeuRail.Web.Client.Tests.Components;

/// <summary>
/// The agent dialog (R10.6): everything an agent holds is set here, which the assistant dialog held as a saved setup
/// before (role, dials, instructions, creativity, reply length), with the tools and limits the Agent widget held.
/// </summary>
public sealed class AgentDialogTests : ClientTestContext
{
    private static readonly AgentDefinition Analyst = new()
    {
        Name = "Analyst",
        Purpose = "Reads the numbers",
        Assistant = "Local",
        Model = "qwen3:4b",
        Role = "critic",
        RoleDials = new Dictionary<string, string> { ["harshness"] = "4" },
        Instructions = "Cite the table.",
        Temperature = 0.2,
        Tools = ["totals"],
        MaxOutputTokens = 800,
        MaxSteps = 5,
        MaxTokens = 20_000,
        AskBeforeEveryCall = true,
    };

    [Fact]
    public async Task Edit_NothingChanged_GivesTheSameAgentBack()
    {
        var dialogs = RenderHosts();
        var shown = ShowAsync(dialogs, Analyst);
        dialogs.WaitForAssertion(() => Assert.NotNull(dialogs.Find("#agent-save")));

        Assert.Contains("Agent Analyst", dialogs.Markup, StringComparison.Ordinal);
        dialogs.On("#agent-save", each => each.Click());
        var agent = await shown;

        Assert.NotNull(agent);
        Assert.True(agent.SameWorkAs(Analyst));
        Assert.Equal(("Analyst", "Reads the numbers", true), (agent.Name, agent.Purpose, agent.AskBeforeEveryCall));
        Assert.Equal("4", agent.RoleDials!["harshness"]);
    }

    [Fact]
    public void Edit_RoleWithDials_ShowsASliderPerDial()
    {
        var dialogs = RenderHosts();
        _ = ShowAsync(dialogs, Analyst);

        var role = RoleCatalog.Find("critic")!;
        dialogs.WaitForAssertion(() => Assert.Equal(role.Dials.Count, dialogs.FindAll("#agent-dials .dial").Count));
        Assert.Contains($"{role.Dials[0].Label}: 4 of {RoleDial.MaxLevel}", dialogs.Markup, StringComparison.Ordinal);
        Assert.Contains($"Good at {role.GoodAt}", dialogs.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Edit_AnotherRole_DropsTheOldRolesDials()
    {
        var dialogs = RenderHosts();
        var shown = ShowAsync(dialogs, Analyst);
        dialogs.WaitForAssertion(() => Assert.NotNull(dialogs.Find("#agent-save")));

        await dialogs.InvokeAsync(() => dialogs.FindComponents<MudSelect<string>>().First(select => select.Instance.Label == "Role").Instance.ValueChanged.InvokeAsync("teacher"));
        dialogs.On("#agent-save", each => each.Click());
        var agent = await shown;

        Assert.Equal(("teacher", null), (agent!.Role, agent.RoleDials));
    }

    [Fact]
    public async Task Edit_NoRoleAndEverythingCleared_LeavesTheSettingsOut()
    {
        var dialogs = RenderHosts();
        var shown = ShowAsync(dialogs, Analyst);
        dialogs.WaitForAssertion(() => Assert.NotNull(dialogs.Find("#agent-save")));

        await dialogs.InvokeAsync(() => dialogs.FindComponents<MudSelect<string>>().First(select => select.Instance.Label == "Role").Instance.ValueChanged.InvokeAsync(null));
        await dialogs.InvokeAsync(() => dialogs.FindComponents<MudSelect<string>>().First(select => select.Instance.Label == "Tools (optional)").Instance.SelectedValuesChanged.InvokeAsync(null));
        dialogs.On("#agent-purpose", each => each.Change(" "));
        dialogs.On("#agent-model", each => each.Change(string.Empty));
        dialogs.On("#agent-instructions", each => each.Change("  "));
        dialogs.On("#agent-ask", each => each.Change(false));
        dialogs.On("#agent-save", each => each.Click());
        var agent = await shown;

        Assert.Equal(
            new AgentDefinition { Name = "Analyst", Assistant = "Local", Temperature = 0.2, MaxOutputTokens = 800, MaxSteps = 5, MaxTokens = 20_000 },
            agent);
    }

    [Fact]
    public void New_NameAnotherAgentHas_CantBeSaved()
    {
        var dialogs = RenderHosts();
        _ = ShowAsync(dialogs, null, names: ["Analyst"]);
        dialogs.WaitForAssertion(() => Assert.NotNull(dialogs.Find("#agent-name")));

        Assert.Contains("New agent", dialogs.Markup, StringComparison.Ordinal);
        dialogs.On("#agent-name", each => each.Input("analyst"));

        dialogs.WaitForAssertion(() => Assert.Equal("The project already has an agent of this name.", dialogs.Find("#agent-problem").TextContent.Trim()));
        Assert.True(dialogs.Find("#agent-save").HasAttribute("disabled"));
    }

    [Fact]
    public void New_OneAssistantInTheWorkspace_IsChosenAlready_AndASecretInTheInstructionsStopsTheSave()
    {
        var dialogs = RenderHosts();
        _ = ShowAsync(dialogs, null, assistants: ["Local"]);
        dialogs.WaitForAssertion(() => Assert.NotNull(dialogs.Find("#agent-name")));
        dialogs.On("#agent-name", each => each.Input("Checker"));
        dialogs.WaitForAssertion(() => Assert.False(dialogs.Find("#agent-save").HasAttribute("disabled")));

        dialogs.On("#agent-instructions", each => each.Change("Use the key sk-abcdefghijklmnopqrstuvwx."));

        dialogs.WaitForAssertion(() => Assert.Contains("look as if they hold a secret", dialogs.Find("#agent-problem").TextContent, StringComparison.Ordinal));
        Assert.True(dialogs.Find("#agent-save").HasAttribute("disabled"));
    }

    [Fact]
    public async Task New_NoAssistantsOrTools_SaysWhereTheyComeFrom_AndCancelGivesNothing()
    {
        var dialogs = RenderHosts();
        var shown = ShowAsync(dialogs, null, assistants: [], tools: []);
        dialogs.WaitForAssertion(() => Assert.NotNull(dialogs.Find("#agent-cancel")));

        Assert.Contains("No assistants yet: add one on the Assistants page.", dialogs.Markup, StringComparison.Ordinal);
        Assert.Contains("No tools yet: an administrator adds them on the Tools page.", dialogs.Markup, StringComparison.Ordinal);
        dialogs.On("#agent-cancel", each => each.Click());

        Assert.Null(await shown);
    }

    [Fact]
    public void Edit_AssistantAndToolTheWorkspaceLacks_AreStillListed()
    {
        var dialogs = RenderHosts();
        _ = ShowAsync(dialogs, Analyst with { Assistant = "Gone", Tools = ["old_tool"] });
        dialogs.WaitForAssertion(() => Assert.NotNull(dialogs.Find("#agent-save")));

        var selects = dialogs.FindComponents<MudSelect<string>>();
        Assert.Equal("Gone", selects.First(select => select.Instance.Label == "Assistant").Instance.GetState(select => select.Value));
        Assert.Equal(["old_tool"], selects.First(select => select.Instance.Label == "Tools (optional)").Instance.GetState(select => select.SelectedValues));
        Assert.False(dialogs.Find("#agent-save").HasAttribute("disabled"));
    }

    private Task<AgentDefinition?> ShowAsync(
        IRenderedComponent<MudDialogProvider> dialogs, AgentDefinition? existing, IReadOnlyList<string>? names = null, IReadOnlyList<string>? assistants = null, IReadOnlyList<string>? tools = null) =>
        dialogs.InvokeAsync(() => AgentDialog.ShowAsync(Services.GetRequiredService<IDialogService>(), existing, names ?? [], assistants ?? ["Local", "Claude"], tools ?? ["totals", "find_order"]));
}
