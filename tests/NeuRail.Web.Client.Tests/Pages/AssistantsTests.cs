using Bunit;
using NeuRail.Core.Roles;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Components;
using NeuRail.Web.Client.Tests.TestDoubles;
using MudBlazor;
using AssistantsPage = NeuRail.Web.Client.Pages.Assistants;

namespace NeuRail.Web.Client.Tests.Pages;

/// <summary>The Assistants page (R1.36): tiles of named model setups, the assistant dialog with roles and dials, Test and delete.</summary>
public sealed class AssistantsTests : ClientTestContext
{
    public AssistantsTests() =>
        Api.Credentials.Add(new CredentialDto(Api.NextId(), "Local", "ollama", new Dictionary<string, string>(), HasSecret: false, IsLocal: true, FakeNeuRailApi.Now));

    [Fact]
    public void Render_NoAssistants_InvitesToAddOne()
    {
        RenderHosts();

        var cut = Render<AssistantsPage>();

        Assert.Equal("No assistants yet. Press Add New to set one up.", cut.Find("#empty").TextContent);
    }

    [Fact]
    public void Render_Assistant_ShowsModelCredentialAndRole()
    {
        Api.AddAssistant("Reviewer", role: "critic");
        RenderHosts();

        var tile = Assert.Single(Render<AssistantsPage>().FindAll("#tiles .tile"));

        Assert.Equal("llama3.2", tile.QuerySelector(".model")?.TextContent);
        Assert.Equal("through Local", tile.QuerySelector(".via")?.TextContent);
        Assert.Equal(RoleCatalog.Find("critic")!.Name, tile.QuerySelector(".role")?.TextContent);
        Assert.Equal("No description", tile.QuerySelector(".description")?.TextContent.Trim());
    }

    [Fact]
    public void RoleText_NoRole_SaysSo() =>
        Assert.Equal("No role", AssistantsPage.RoleText(new AssistantDto(Guid.NewGuid(), "A", null, "Local", "m", null, new Dictionary<string, string>(), null, null, null, FakeNeuRailApi.Now, FakeNeuRailApi.Now)));

    [Fact]
    public void Add_NameAndModel_CreatesItWithTheOnlyCredential()
    {
        var dialogs = RenderHosts();
        var cut = Render<AssistantsPage>();
        cut.On("#add", each => each.Click());

        dialogs.WaitForAssertion(() => Assert.Contains("GetCredentials", Api.Calls));
        dialogs.On("#assistant-name", each => each.Input("Reviewer"));
        dialogs.On("#assistant-model", each => each.Input("llama3.2"));
        dialogs.On("#assistant-save", each => each.Click());

        cut.WaitForAssertion(() => Assert.Contains("CreateAssistant Reviewer|Local|llama3.2|", Api.Calls));
        cut.WaitForAssertion(() => Assert.Single(cut.FindAll(".assistant")));
    }

    [Fact]
    public void Add_WithoutAModel_CantSave()
    {
        var dialogs = RenderHosts();
        Render<AssistantsPage>().On("#add", each => each.Click());

        dialogs.On("#assistant-name", each => each.Input("Reviewer"));

        Assert.True(dialogs.Find("#assistant-save").HasAttribute("disabled"));
        Assert.Empty(dialogs.FindAll("#assistant-test"));
    }

    [Fact]
    public void Add_NameInUse_ShowsTheServersProblem()
    {
        Api.AddAssistant("Reviewer");
        var dialogs = RenderHosts();
        Render<AssistantsPage>().On("#add", each => each.Click());

        dialogs.On("#assistant-name", each => each.Input("reviewer"));
        dialogs.On("#assistant-model", each => each.Input("m"));
        dialogs.On("#assistant-save", each => each.Click());

        dialogs.WaitForAssertion(() => Assert.Contains("An assistant named \"reviewer\" already exists.", dialogs.Markup, StringComparison.Ordinal));
    }

    [Fact]
    public void Edit_RoleWithDials_ShowsASliderPerDialAndTest()
    {
        var assistant = Api.AddAssistant("Reviewer", role: "critic");
        var dialogs = RenderHosts();
        var cut = Render<AssistantsPage>();

        cut.On($"#edit-{assistant.Id}", each => each.Click());

        var role = RoleCatalog.Find("critic")!;
        dialogs.WaitForAssertion(() => Assert.Equal(role.Dials.Count, dialogs.FindAll("#assistant-dials .dial").Count));
        Assert.Contains($"{role.Dials[0].Label}: {RoleDial.DefaultLevel} of {RoleDial.MaxLevel}", dialogs.Markup, StringComparison.Ordinal);
        dialogs.On("#assistant-test", each => each.Click());
        dialogs.WaitForAssertion(() => Assert.Contains("“Hello!”", dialogs.Find("#assistant-test-result").TextContent, StringComparison.Ordinal));
        Assert.Contains($"TestAssistant {assistant.Id}", Api.Calls);
    }

    [Fact]
    public void Delete_UsedByProjects_NamesThemAndDeletesOnConfirm()
    {
        var assistant = Api.AddAssistant("Reviewer");
        Api.AssistantUsage[assistant.Id] = ["Essay"];
        var dialogs = RenderHosts();
        var cut = Render<AssistantsPage>();
        cut.On($"#delete-{assistant.Id}", each => each.Click());

        dialogs.WaitForAssertion(() => Assert.Contains("Essay", dialogs.Markup, StringComparison.Ordinal));
        ClickButton(dialogs, "Delete");

        cut.WaitForAssertion(() => Assert.Contains($"DeleteAssistant {assistant.Id}", Api.Calls));
    }

    [Fact]
    public async Task RoleDialSliders_SlideOne_KeepsTheOthersAtTheirLevel()
    {
        var role = RoleCatalog.Starter.First(item => item.Dials.Count > 1);
        IReadOnlyDictionary<string, string>? changed = null;
        Render<MudPopoverProvider>();
        var cut = Render<RoleDialSliders>(parameters => parameters
            .Add(p => p.Role, role)
            .Add(p => p.Levels, new Dictionary<string, string> { [role.Dials[1].Id] = "5" })
            .Add(p => p.LevelsChanged, levels => changed = levels));

        await cut.InvokeAsync(() => cut.FindComponents<MudSlider<int>>()[0].Instance.ValueChanged.InvokeAsync(1));

        Assert.Equal("1", changed![role.Dials[0].Id]);
        Assert.Equal("5", changed[role.Dials[1].Id]);
    }

    [Fact]
    public void RoleDialSliders_NoRole_RendersNothing()
    {
        var cut = Render<RoleDialSliders>(parameters => parameters.Add(p => p.Role, null));

        Assert.Empty(cut.Markup.Trim());
    }
}
