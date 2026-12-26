using Bunit;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Components;
using NeuRail.Web.Client.Tests.TestDoubles;
using Microsoft.AspNetCore.Components;
using MudBlazor;
using ApiKeysPage = NeuRail.Web.Client.Pages.ApiKeys;

namespace NeuRail.Web.Client.Tests.Pages;

/// <summary>
/// The Credentials page, the vault (R1.39, Q19, R10.1): laid out like Projects (tiles or a list, pages of six, search, Add New); the key
/// dialog creates a key, edits its description or replaces its value, and never shows a stored value; the delete
/// confirmation names the projects using a key.
/// </summary>
public sealed class ApiKeysTests : ClientTestContext
{
    [Fact]
    public void Render_NoKeys_InvitesToAddOne()
    {
        var cut = RenderKeys();

        Assert.Equal("No credentials yet. Press Add New to store a secret.", cut.Find("#empty").TextContent);
        Assert.Equal("Search credentials", cut.Find("#search").GetAttribute("aria-label"));
    }

    [Fact]
    public void Render_Key_ShowsNameMaskDescriptionAndReference()
    {
        var key = Api.AddApiKey("OpenAIKey", "Production account");

        var cut = RenderKeys();

        var tile = Assert.Single(cut.FindAll("#tiles .tile"));
        Assert.Equal("OpenAIKey", tile.QuerySelector(".tile-link")?.TextContent);
        Assert.Equal("Value hidden", tile.QuerySelector(".secret .visually-hidden")?.TextContent);
        Assert.Equal("aria-hidden", tile.QuerySelector(".mask")?.Attributes["aria-hidden"]?.Name);
        Assert.Equal("Production account", tile.QuerySelector(".description")?.TextContent);
        Assert.Equal("$api:OpenAIKey", tile.QuerySelector(".reference")?.TextContent);
        Assert.Contains($"accent-{ListPage.AccentOf(key.Id)}", tile.ClassList);
        Assert.Equal("Edit OpenAIKey", tile.QuerySelector($"#edit-{key.Id}")?.GetAttribute("aria-label"));
        Assert.StartsWith("Set ", tile.QuerySelector(".updated")?.TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Render_KeyWithoutHosts_WarnsThatRunsRefuseIt()
    {
        var key = Api.AddApiKey("OldKey");

        var cut = RenderKeys();

        Assert.Contains("nothing sends this secret until you add the servers it may go to", cut.Find($"#unbound-{key.Id}").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Render_KeyWithHosts_HasNoWarning()
    {
        var key = Api.AddApiKey("OpenAIKey");
        Api.ApiKeys[0] = key with { Hosts = "api.openai.com" };

        var cut = RenderKeys();

        Assert.Empty(cut.FindAll($"#unbound-{key.Id}"));
        Assert.Contains("Only to api.openai.com", cut.Find(".bounds").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Render_ListPreference_ShowsARowPerKey()
    {
        Preferences.Initialize(PreferencesDto.Default with { ProjectView = ListView.List });
        Api.AddApiKey("OpenAIKey", "Models");
        Api.AddApiKey("Stripe");

        var cut = RenderKeys();

        var rows = cut.FindAll("#list tbody tr");
        Assert.Equal(2, rows.Count);
        Assert.Contains("Models", rows[0].TextContent, StringComparison.Ordinal);
        Assert.Contains("No description", rows[1].TextContent, StringComparison.Ordinal);
        Assert.Equal("$api:Stripe", rows[1].QuerySelector(".reference")?.TextContent);
        Assert.Empty(cut.FindAll("#tiles"));
    }

    [Fact]
    public void ChangeView_ToList_SavesThePreference()
    {
        Api.AddApiKey("OpenAIKey");
        var cut = RenderKeys();

        cut.On("#view-list", each => each.Click());

        Assert.NotNull(cut.Find("#list"));
        Assert.Equal(ListView.List, Assert.Single(Api.SavedPreferences).ProjectView);
    }

    [Fact]
    public async Task Search_Text_AsksTheServerFromPageOne()
    {
        Api.AddApiKey("OpenAIKey", "Models");
        Api.AddApiKey("Payments", "Stripe account");
        var cut = RenderKeys();

        await cut.InvokeAsync(() => cut.FindComponents<MudTextField<string>>()[0].Instance.ValueChanged.InvokeAsync("stripe"));

        Assert.Equal("GetApiKeys stripe|1|6", Api.Calls[^1]);
        Assert.Contains("Payments", Assert.Single(cut.FindAll(".api-key")).TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Search_NoMatch_SaysSo()
    {
        Api.AddApiKey("OpenAIKey");
        var cut = RenderKeys();

        cut.On(_ => cut.FindComponents<MudTextField<string>>()[0].Instance.ValueChanged.InvokeAsync("zzz"));

        cut.WaitForAssertion(() => Assert.Equal("No credential matches the search.", cut.Find("#empty").TextContent));
    }

    [Fact]
    public async Task Pages_SevenKeys_ShowsSixThenOne()
    {
        for (var i = 1; i <= 7; i++)
        {
            Api.AddApiKey($"Key{i}");
        }

        var cut = RenderKeys();

        Assert.Equal(6, cut.FindAll(".api-key").Count);
        await cut.InvokeAsync(() => cut.FindComponent<MudPagination>().Instance.SelectedChanged.InvokeAsync(2));

        Assert.Equal("Items 7 to 7 of 7", cut.Find("#range").TextContent);
    }

    [Fact]
    public void Add_Key_SendsTheValueInAPasswordFieldAndListsTheKey()
    {
        var dialogs = RenderHosts();
        var cut = Render<ApiKeysPage>();
        cut.On("#add", each => each.Click());

        var value = dialogs.Find("#api-key-value");
        Assert.Equal(("password", "new-password"), (value.GetAttribute("type"), value.GetAttribute("autocomplete")));
        dialogs.On("#api-key-name", each => each.Input(" OpenAIKey "));
        dialogs.On("#api-key-description", each => each.Input(" Production "));
        Assert.True(dialogs.Find("#api-key-save").HasAttribute("disabled"));
        dialogs.On("#api-key-value", each => each.Input("sk-123"));
        Assert.Contains("Used as $api:OpenAIKey.", dialogs.Markup, StringComparison.Ordinal);
        dialogs.On("#api-key-save", each => each.Click());

        cut.WaitForAssertion(() => Assert.Contains("CreateApiKey OpenAIKey|Production|sk-123", Api.Calls));
        cut.WaitForAssertion(() => Assert.Single(cut.FindAll(".api-key")));
        Assert.DoesNotContain("sk-123", cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Add_RevealToggle_ShowsWhatIsTyped()
    {
        var dialogs = RenderHosts();
        Render<ApiKeysPage>().On("#add", each => each.Click());

        await dialogs.InvokeAsync(() => dialogs.FindComponents<MudTextField<string>>().Single(field => field.Instance.InputType == InputType.Password).Instance.OnAdornmentClick.InvokeAsync());

        Assert.Equal("text", dialogs.Find("#api-key-value").GetAttribute("type"));
    }

    [Fact]
    public async Task Add_MultiLine_UsesATextAreaWithoutAutocomplete()
    {
        var dialogs = RenderHosts();
        Render<ApiKeysPage>().On("#add", each => each.Click());

        await dialogs.InvokeAsync(() => dialogs.FindComponent<MudSwitch<bool>>().Instance.ValueChanged.InvokeAsync(true));

        var value = dialogs.Find("#api-key-value");
        Assert.Equal(("TEXTAREA", "off"), (value.TagName, value.GetAttribute("autocomplete")));
    }

    [Theory]
    [InlineData("1st")]
    [InlineData("has space")]
    public void Add_InvalidName_ShowsTheRuleAndCantSave(string name)
    {
        var dialogs = RenderHosts();
        Render<ApiKeysPage>().On("#add", each => each.Click());

        dialogs.On("#api-key-name", each => each.Input(name));
        dialogs.On("#api-key-value", each => each.Input("sk-123"));

        Assert.Contains("Start with a letter or _", dialogs.Markup, StringComparison.Ordinal);
        Assert.True(dialogs.Find("#api-key-save").HasAttribute("disabled"));
    }

    [Fact]
    public void Add_OnlySpaces_SaysWhyAndCantSave()
    {
        var dialogs = RenderHosts();
        Render<ApiKeysPage>().On("#add", each => each.Click());

        dialogs.On("#api-key-name", each => each.Input("Key"));
        dialogs.On("#api-key-value", each => each.Input("   "));

        Assert.Contains("not only spaces", dialogs.Markup, StringComparison.Ordinal);
        Assert.True(dialogs.Find("#api-key-save").HasAttribute("disabled"));
    }

    [Fact]
    public void Add_NameInUse_ShowsTheServersProblemAndStaysOpen()
    {
        Api.AddApiKey("OpenAIKey");
        var dialogs = RenderHosts();
        var cut = Render<ApiKeysPage>();
        cut.On("#add", each => each.Click());

        dialogs.On("#api-key-name", each => each.Input("openaikey"));
        dialogs.On("#api-key-value", each => each.Input("sk-123"));
        dialogs.On("#api-key-save", each => each.Click());

        dialogs.WaitForAssertion(() => Assert.Contains("An API key named \"openaikey\" already exists.", dialogs.Markup, StringComparison.Ordinal));
        Assert.NotNull(dialogs.Find("#api-key-name"));
        Assert.Single(Api.ApiKeys);
    }

    [Fact]
    public void Add_Cancelled_CreatesNothing()
    {
        var dialogs = RenderHosts();
        Render<ApiKeysPage>().On("#add", each => each.Click());

        dialogs.On("#api-key-cancel", each => each.Click());

        dialogs.WaitForAssertion(() => Assert.Empty(dialogs.FindAll("#api-key-name")));
        Assert.DoesNotContain(Api.Calls, call => call.StartsWith("CreateApiKey", StringComparison.Ordinal));
    }

    [Fact]
    public void Edit_EmptyValue_KeepsTheStoredOneAndChangesTheDescription()
    {
        var key = Api.AddApiKey("OpenAIKey", "Old");
        var dialogs = RenderHosts();
        var cut = Render<ApiKeysPage>();
        cut.On($"#edit-{key.Id}", each => each.Click());

        var name = dialogs.Find("#api-key-name");
        Assert.Equal("OpenAIKey", name.GetAttribute("value"));
        Assert.True(name.HasAttribute("disabled"));
        Assert.Equal(string.Empty, dialogs.Find("#api-key-value").GetAttribute("value") ?? string.Empty);
        Assert.Contains("Leave it empty to keep the value", dialogs.Markup, StringComparison.Ordinal);
        dialogs.On("#api-key-description", each => each.Input("New"));
        dialogs.On("#api-key-save", each => each.Click());

        cut.WaitForAssertion(() => Assert.Contains($"UpdateApiKey {key.Id}|New|(keep)", Api.Calls));
        cut.WaitForAssertion(() => Assert.Contains("New", Assert.Single(cut.FindAll(".api-key")).TextContent, StringComparison.Ordinal));
    }

    [Fact]
    public void Edit_NewValue_ReplacesIt()
    {
        var key = Api.AddApiKey("OpenAIKey");
        var dialogs = RenderHosts();
        var cut = Render<ApiKeysPage>();
        cut.On(".tile-link", each => each.Click());

        dialogs.On("#api-key-value", each => each.Input("sk-new"));
        dialogs.On("#api-key-save", each => each.Click());

        cut.WaitForAssertion(() => Assert.Contains($"UpdateApiKey {key.Id}||sk-new", Api.Calls));
    }

    [Fact]
    public void Delete_UsedByProjects_NamesThemAndDeletesOnConfirm()
    {
        var key = Api.AddApiKey("OpenAIKey");
        Api.ApiKeyUsage[key.Id] = ["Hello World"];
        var dialogs = RenderHosts();
        var cut = Render<ApiKeysPage>();
        cut.On($"#delete-{key.Id}", each => each.Click());

        Assert.Contains("Delete credential", dialogs.Markup, StringComparison.Ordinal);
        Assert.Contains("These projects still use $api:OpenAIKey, which will stop working: Hello World.", dialogs.Markup, StringComparison.Ordinal);
        ClickButton(dialogs, "Delete");

        cut.WaitForAssertion(() => Assert.Equal("No credentials yet. Press Add New to store a secret.", cut.Find("#empty").TextContent));
        Assert.Contains($"DeleteApiKey {key.Id}", Api.Calls);
    }

    [Fact]
    public void Delete_UsedByAssistants_NamesThem()
    {
        var key = Api.AddApiKey("OpenAIKey");
        Api.ApiKeyAssistants[key.Id] = ["Analyst", "Writer"];
        var dialogs = RenderHosts();
        var cut = Render<ApiKeysPage>();

        cut.On($"#delete-{key.Id}", each => each.Click());

        Assert.Contains("The assistants Analyst, Writer use it and will stop working.", dialogs.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Delete_Kept_DeletesNothing()
    {
        var key = Api.AddApiKey("OpenAIKey");
        var dialogs = RenderHosts();
        var cut = Render<ApiKeysPage>();
        cut.On($"#delete-{key.Id}", each => each.Click());

        Assert.Contains("No saved project uses it.", dialogs.Markup, StringComparison.Ordinal);
        ClickButton(dialogs, "Keep");

        dialogs.WaitForAssertion(() => Assert.DoesNotContain("No saved project uses it.", dialogs.Markup, StringComparison.Ordinal));
        Assert.DoesNotContain(Api.Calls, call => call.StartsWith("DeleteApiKey", StringComparison.Ordinal));
    }

    [Fact]
    public void Delete_UsageFails_ShowsTheMessageAndAsksNothing()
    {
        var key = Api.AddApiKey("OpenAIKey");
        Api.FailWith(nameof(INeuRailApi.GetApiKeyUsageAsync), new ApiException("NeuRail can't reach the server.", ApiException.Unreachable));
        var dialogs = RenderHosts();
        var cut = Render<ApiKeysPage>();

        cut.On($"#delete-{key.Id}", each => each.Click());

        Assert.Equal("NeuRail can't reach the server.", cut.Find("#error").TextContent.Trim());
        Assert.DoesNotContain("Delete credential", dialogs.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Render_Prerendering_ShowsLoadingAndCallsNothing()
    {
        SetRendererInfo(new RendererInfo("Static", isInteractive: false));

        var cut = RenderKeys();

        Assert.NotNull(cut.Find("#loading"));
        Assert.Empty(Api.Calls);
    }

    [Fact]
    public async Task Helpers_NullArguments_Throw()
    {
        Assert.Throws<ArgumentNullException>(() => ApiKeysPage.Reference(null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => ApiKeyDialog.ShowAsync(null!, "t", "s"));
        await Assert.ThrowsAsync<ArgumentNullException>(() => ReferenceDelete.ConfirmAsync(null!, Core.References.ReferenceSyntax.ApiKey, "n", []));
    }

    private IRenderedComponent<ApiKeysPage> RenderKeys()
    {
        Render<MudPopoverProvider>();
        return Render<ApiKeysPage>();
    }
}
