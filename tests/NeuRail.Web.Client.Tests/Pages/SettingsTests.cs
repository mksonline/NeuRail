using Bunit;
using MudBlazor;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Pages;
using NeuRail.Web.Client.Tests.TestDoubles;

namespace NeuRail.Web.Client.Tests.Pages;

/// <summary>The Settings page (R1.30): the theme, the widget panel mode, the editor view and Memory (R2.7), each saved at once.</summary>
public sealed class SettingsTests : ClientTestContext
{
    [Fact]
    public void Render_ShowsTheCurrentChoices()
    {
        Preferences.Initialize(new PreferencesDto(ThemeMode.Dark, ListView.List, WidgetPanelMode.Docked, EditorView.Expert));

        var cut = Render<Settings>();

        Assert.Equal("Settings", cut.Find("#title").TextContent);
        Assert.Equal(
            ["Dark theme", "Docked: stays at the left of the canvas", "Expert: every setting, ready to change"],
            cut.FindAll(".mud-radio input:checked").Select(input => input.ParentElement!.ParentElement!.TextContent.Trim()));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    public void Choose_SavesThatChoiceOnly(int group, int option)
    {
        var cut = Render<Settings>();

        cut.On(screen => screen.FindAll(".mud-radio-group")[group].QuerySelectorAll("input")[option].Click());

        var change = Assert.Single(Api.SavedPreferences);
        Assert.Equal(
            group switch
            {
                0 => new PreferencesChangeDto(Theme: ThemeMode.Dark),
                1 => new PreferencesChangeDto(WidgetPanel: WidgetPanelMode.Docked),
                _ => new PreferencesChangeDto(EditorView: EditorView.Expert),
            },
            change);
        cut.WaitForAssertion(() => Assert.Equal(3, cut.FindAll(".mud-radio input:checked").Count));
    }

    [Fact]
    public void Choose_NotSaved_SaysSo()
    {
        Api.FailWith(nameof(INeuRailApi.SavePreferencesAsync), new ApiException("The server answered 500.", 500));
        var cut = Render<Settings>();

        cut.On(screen => screen.FindAll(".mud-radio-group")[0].QuerySelectorAll("input")[1].Click());

        Assert.Equal("Your choice applies now, but it couldn't be saved: The server answered 500.", cut.Find("#error").TextContent.Trim());
    }

    [Fact]
    public void Choose_SessionExpired_GoesToSignIn()
    {
        Api.FailWith(nameof(INeuRailApi.SavePreferencesAsync), new ApiException("Sign in.", ApiException.Unauthorized));
        var cut = Render<Settings>();

        cut.On(screen => screen.FindAll(".mud-radio-group")[1].QuerySelectorAll("input")[1].Click());

        Assert.Contains("account/login", Navigation.Uri, StringComparison.Ordinal);
    }

    [Fact]
    public void PreferencesChangeDto_AppliesOnlyWhatItNames()
    {
        var before = new PreferencesDto(ThemeMode.Dark, ListView.List, WidgetPanelMode.Docked, EditorView.Expert);

        Assert.Equal(before with { EditorView = EditorView.Designer }, new PreferencesChangeDto(EditorView: EditorView.Designer).ApplyTo(before));
        Assert.Equal(before with { WidgetPanel = WidgetPanelMode.Floating }, new PreferencesChangeDto(WidgetPanel: WidgetPanelMode.Floating).ApplyTo(before));
        Assert.Equal(before with { RememberChats = true }, new PreferencesChangeDto(RememberChats: true).ApplyTo(before));
        Assert.Equal(new PreferencesDto(ThemeMode.Light, ListView.Tiles, WidgetPanelMode.Floating, EditorView.Designer, false), PreferencesDto.Default);
    }

    [Fact]
    public async Task RememberChats_Switched_SavesItOnly()
    {
        var cut = Render<Settings>();

        await cut.InvokeAsync(() => cut.FindComponent<MudSwitch<bool>>().Instance.ValueChanged.InvokeAsync(true));

        Assert.Equal(new PreferencesChangeDto(RememberChats: true), Assert.Single(Api.SavedPreferences));
        Assert.True(Preferences.Current.RememberChats);
    }

    [Fact]
    public void RememberedChats_None_SaysSo()
    {
        var cut = Render<Settings>();

        cut.WaitForAssertion(() => Assert.Equal("No chats are remembered.", cut.Find("#remembered-empty").TextContent.Trim()));
    }

    [Fact]
    public void RememberedChats_ListsEachWithItsProject()
    {
        var project = Api.AddProject("Ask the contracts");
        Api.AddConversation(project.Id, "Which contracts end in 2027?", "and their values?");

        var cut = Render<Settings>();

        cut.WaitForAssertion(() => Assert.Single(cut.FindAll(".remembered-chat")));
        Assert.Equal("Which contracts end in 2027?", cut.Find(".remembered-chat-title").TextContent.Trim());
        Assert.Contains("Ask the contracts · 2 turns", cut.Find(".remembered-chat").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void RememberedChat_Show_ShowsItsTurnsAndHideHidesThem()
    {
        var project = Api.AddProject("Ask");
        Api.AddConversation(project.Id, "First?", "Second?");
        var cut = Render<Settings>();
        cut.WaitForAssertion(() => cut.Find(".remembered-show"));

        cut.On(".remembered-show", each => each.Click());
        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll(".remembered-turn").Count));
        var questions = cut.FindAll(".remembered-turn .chat-question").Select(element => element.TextContent).ToList();
        var answer = cut.Find(".remembered-turn .chat-text").TextContent;
        cut.On(".remembered-show", each => each.Click());

        Assert.Equal(["First?", "Second?"], questions);
        Assert.Equal("Answer to First?", answer);
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".remembered-turn")));
    }

    [Fact]
    public void RememberedChat_ShowDeletedElsewhere_SaysSo()
    {
        var project = Api.AddProject("Ask");
        Api.AddConversation(project.Id, "First?");
        var cut = Render<Settings>();
        cut.WaitForAssertion(() => cut.Find(".remembered-show"));
        Api.Conversations.Clear();

        cut.On(".remembered-show", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal("That chat was deleted.", cut.Find("#error").TextContent.Trim()));
        cut.WaitForAssertion(() => cut.Find("#remembered-empty"));
    }

    [Fact]
    public void RememberedChat_DeleteConfirmed_DeletesIt()
    {
        var project = Api.AddProject("Ask");
        var conversation = Api.AddConversation(project.Id, "First?");
        var dialogs = RenderHosts();
        var cut = Render<Settings>();
        cut.WaitForAssertion(() => cut.Find(".remembered-delete"));
        cut.On(".remembered-delete", each => each.Click());

        Button(dialogs, "Delete").Click();

        cut.WaitForAssertion(() => Assert.Contains($"DeleteConversation {conversation.Id}", Api.Calls));
        cut.WaitForAssertion(() => cut.Find("#remembered-empty"));
    }

    [Fact]
    public void RememberedChat_DeleteKept_KeepsIt()
    {
        var project = Api.AddProject("Ask");
        Api.AddConversation(project.Id, "First?");
        var dialogs = RenderHosts();
        var cut = Render<Settings>();
        cut.WaitForAssertion(() => cut.Find(".remembered-delete"));
        cut.On(".remembered-delete", each => each.Click());

        Button(dialogs, "Keep").Click();

        Assert.DoesNotContain(Api.Calls, call => call.StartsWith("DeleteConversation", StringComparison.Ordinal));
        Assert.Single(cut.FindAll(".remembered-chat"));
    }

    [Fact]
    public void RememberedChats_DeleteAllConfirmed_DeletesThemAll()
    {
        var project = Api.AddProject("Ask");
        Api.AddConversation(project.Id, "First?");
        Api.AddConversation(project.Id, "Second?");
        var dialogs = RenderHosts();
        var cut = Render<Settings>();
        cut.WaitForAssertion(() => cut.Find("#remembered-delete-all"));
        cut.On("#remembered-delete-all", each => each.Click());

        Button(dialogs, "Delete all").Click();

        cut.WaitForAssertion(() => Assert.Contains("DeleteConversations", Api.Calls));
        cut.WaitForAssertion(() => cut.Find("#remembered-empty"));
    }

    [Fact]
    public void RememberedChats_DeleteFails_SaysWhy()
    {
        var project = Api.AddProject("Ask");
        Api.AddConversation(project.Id, "First?");
        Api.FailWith(nameof(INeuRailApi.DeleteConversationsAsync), new ApiException("The server answered 500.", 500));
        var dialogs = RenderHosts();
        var cut = Render<Settings>();
        cut.WaitForAssertion(() => cut.Find("#remembered-delete-all"));
        cut.On("#remembered-delete-all", each => each.Click());

        Button(dialogs, "Delete all").Click();

        cut.WaitForAssertion(() => Assert.Equal("The server answered 500.", cut.Find("#error").TextContent.Trim()));
    }

    [Fact]
    public void RememberedChats_ListFails_SaysWhy()
    {
        Api.FailWith(nameof(INeuRailApi.GetConversationsAsync), new ApiException("The server answered 500.", 500));

        var cut = Render<Settings>();

        cut.WaitForAssertion(() => Assert.Equal("The remembered chats couldn't be loaded: The server answered 500.", cut.Find("#error").TextContent.Trim()));
    }

    [Fact]
    public void RememberedChats_SessionExpired_GoesToSignIn()
    {
        Api.FailWith(nameof(INeuRailApi.GetConversationsAsync), new ApiException("Sign in.", ApiException.Unauthorized));

        Render<Settings>();

        Assert.Contains("account/login", Navigation.Uri, StringComparison.Ordinal);
    }
}
