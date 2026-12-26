using Bunit;
using NeuRail.Core.Roles;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Components;
using NeuRail.Web.Client.Tests.TestDoubles;
using MudBlazor;
using AssistantsPage = NeuRail.Web.Client.Pages.Assistants;

namespace NeuRail.Web.Client.Tests.Pages;

/// <summary>
/// The Assistants page (R1.36, R10.2): tiles of the workspace's AIs, the assistant dialog with its provider, address,
/// credential and models, roles and dials, Test and delete.
/// </summary>
public sealed class AssistantsTests : ClientTestContext
{
    public AssistantsTests()
    {
        Api.Kinds.Add(new CredentialKindDto("ollama", "Ollama", [
            new CredentialFieldDto("baseUrl", "Base URL", false, true, "http://localhost:11434", "http://localhost:11434", "Where Ollama listens."),
        ], IsAssistant: true));
        Api.Kinds.Add(new CredentialKindDto("openai-compatible", "OpenAI-compatible", [
            new CredentialFieldDto("baseUrl", "Base URL", false, true, "https://api.openai.com/v1", null, null),
            new CredentialFieldDto("apiKey", "API key", true, false, null, null, null),
        ], IsAssistant: true));
        Api.Kinds.Add(new CredentialKindDto("database", "Database", [new CredentialFieldDto("engine", "Engine", false, true, null, null, null)]));
    }

    [Fact]
    public void Render_NoAssistants_InvitesToAddOne()
    {
        RenderHosts();

        var cut = Render<AssistantsPage>();

        Assert.Equal("No assistants yet. Press Add New to set one up.", cut.Find("#empty").TextContent);
    }

    [Fact]
    public void Render_Assistant_ShowsModelAddressAndCredential_AndNoRole()
    {
        // The role an assistant held as a saved setup is an agent's since DEC-172: the tile no longer says one.
        var assistant = Api.AddAssistant("Reviewer", "OpenAiKey", role: "critic");
        RenderHosts();

        var tile = Assert.Single(Render<AssistantsPage>().FindAll("#tiles .tile"));

        Assert.Equal("llama3.2", tile.QuerySelector(".model")?.TextContent);
        Assert.Equal("at http://localhost:11434 with OpenAiKey", tile.QuerySelector(".via")?.TextContent);
        Assert.NotNull(tile.QuerySelector($"#local-{assistant.Id}"));
        Assert.Null(tile.QuerySelector(".role"));
        Assert.DoesNotContain(RoleCatalog.Find("critic")!.Name, tile.TextContent, StringComparison.Ordinal);
        Assert.Equal("No description", tile.QuerySelector(".description")?.TextContent.Trim());
    }

    [Fact]
    public void Add_ProviderAndModel_CreatesItWithTheProvidersDefaults()
    {
        var dialogs = RenderHosts();
        var cut = Render<AssistantsPage>();
        cut.On("#add", each => each.Click());

        dialogs.WaitForAssertion(() => Assert.Contains("GetCredentialKinds", Api.Calls));
        dialogs.On("#assistant-name", each => each.Input("Reviewer"));
        PickProvider(dialogs, "ollama");
        dialogs.On("#assistant-models", each => each.Input("llama3.2\nqwen3:4b"));
        dialogs.On("#assistant-save", each => each.Click());

        cut.WaitForAssertion(() => Assert.Contains("CreateAssistant Reviewer|ollama||llama3.2,qwen3:4b|", Api.Calls));
        cut.WaitForAssertion(() => Assert.Single(cut.FindAll(".assistant")));
        Assert.Equal("http://localhost:11434", Assert.Single(Api.Assistants).Settings["baseUrl"]);
    }

    [Fact]
    public void Add_OnlyDatabasesAreNotProviders_AndASecretIsPickedNotTyped()
    {
        Api.AddApiKey("OpenAiKey");
        var dialogs = RenderHosts();
        Render<AssistantsPage>().On("#add", each => each.Click());
        dialogs.WaitForAssertion(() => Assert.Contains("GetCredentialKinds", Api.Calls));

        Assert.Empty(dialogs.FindAll("#assistant-credential"));
        PickProvider(dialogs, "openai-compatible");

        // The key is a credential of the vault, picked by name: the form has no field to type it in.
        Assert.NotNull(dialogs.Find("#assistant-credential"));
        Assert.Empty(dialogs.FindAll("#assistant-field-apiKey"));
        Assert.Empty(dialogs.FindAll("input[type=password]"));
        Assert.NotNull(dialogs.Find("#assistant-field-baseUrl"));
    }

    [Fact]
    public void Add_WithoutAProvider_CantSave()
    {
        var dialogs = RenderHosts();
        Render<AssistantsPage>().On("#add", each => each.Click());

        dialogs.On("#assistant-name", each => each.Input("Reviewer"));

        Assert.True(dialogs.Find("#assistant-save").HasAttribute("disabled"));
        Assert.Empty(dialogs.FindAll("#assistant-test"));
    }

    [Fact]
    public void Add_ListModels_AsksTheServerAndKeepsWhatWasTypedFirst()
    {
        var dialogs = RenderHosts();
        Render<AssistantsPage>().On("#add", each => each.Click());
        dialogs.WaitForAssertion(() => Assert.Contains("GetCredentialKinds", Api.Calls));
        PickProvider(dialogs, "ollama");
        dialogs.On("#assistant-models", each => each.Input("mine"));

        dialogs.On("#assistant-list-models", each => each.Click());

        dialogs.WaitForAssertion(() => Assert.Contains("ListAssistantModels ollama||http://localhost:11434", Api.Calls));
        dialogs.WaitForAssertion(() => Assert.Contains("2 listed", dialogs.Find("#assistant-models-note").TextContent, StringComparison.Ordinal));
        Assert.Equal("mine\nllama3.2\nqwen3:4b", dialogs.Find("#assistant-models").GetAttribute("value"));
    }

    [Fact]
    public void Add_ListModelsRefused_SaysWhy()
    {
        Api.AssistantModels = new AssistantModelsDto(false, [], "The credential \"Key\" is bound to api.openai.com.", "Add the host to the credential.");
        var dialogs = RenderHosts();
        Render<AssistantsPage>().On("#add", each => each.Click());
        dialogs.WaitForAssertion(() => Assert.Contains("GetCredentialKinds", Api.Calls));
        PickProvider(dialogs, "ollama");

        dialogs.On("#assistant-list-models", each => each.Click());

        dialogs.WaitForAssertion(() => Assert.Contains("bound to api.openai.com. Add the host", dialogs.Find("#assistant-models-note").TextContent, StringComparison.Ordinal));
    }

    [Fact]
    public void Add_NameInUse_ShowsTheServersProblem()
    {
        Api.AddAssistant("Reviewer");
        var dialogs = RenderHosts();
        Render<AssistantsPage>().On("#add", each => each.Click());
        dialogs.WaitForAssertion(() => Assert.Contains("GetCredentialKinds", Api.Calls));

        dialogs.On("#assistant-name", each => each.Input("reviewer"));
        PickProvider(dialogs, "ollama");
        dialogs.On("#assistant-save", each => each.Click());

        dialogs.WaitForAssertion(() => Assert.Contains("An assistant named \"reviewer\" already exists.", dialogs.Markup, StringComparison.Ordinal));
    }

    [Fact]
    public void Edit_AssistantWithASavedRole_ShowsNoRoleFieldsKeepsTheRoleAndTests()
    {
        // The role and its dials are an agent's since DEC-172 (AgentDialogTests has the sliders); what the assistant
        // held stays in its row untouched, so a workflow saved before agents still upgrades with it.
        var assistant = Api.AddAssistant("Reviewer", role: "critic");
        var dialogs = RenderHosts();
        var cut = Render<AssistantsPage>();

        cut.On($"#edit-{assistant.Id}", each => each.Click());

        dialogs.WaitForAssertion(() => Assert.NotNull(dialogs.Find("#assistant-test")));
        Assert.Empty(dialogs.FindAll("#assistant-dials .dial"));
        Assert.Empty(dialogs.FindAll("#assistant-role, #assistant-system-prompt, #assistant-temperature, #assistant-max-tokens"));
        dialogs.On("#assistant-test", each => each.Click());
        dialogs.WaitForAssertion(() => Assert.Contains("“Hello!”", dialogs.Find("#assistant-test-result").TextContent, StringComparison.Ordinal));
        Assert.Contains($"TestAssistant {assistant.Id}", Api.Calls);
        dialogs.On("#assistant-save", each => each.Click());
        cut.WaitForAssertion(() => Assert.Contains(
            Api.Calls,
            call => call.StartsWith($"UpdateAssistant {assistant.Id}|Reviewer|", StringComparison.Ordinal) && call.EndsWith("|critic", StringComparison.Ordinal)));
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

    // The provider is the dialog's first select.
    private static void PickProvider(IRenderedComponent<MudDialogProvider> dialogs, string id) =>
        dialogs.On(_ => dialogs.FindComponents<MudSelect<string>>()[0].Instance.ValueChanged.InvokeAsync(id));

    [Fact]
    public void RoleDialSliders_NoRole_RendersNothing()
    {
        var cut = Render<RoleDialSliders>(parameters => parameters.Add(p => p.Role, null));

        Assert.Empty(cut.Markup.Trim());
    }
}
