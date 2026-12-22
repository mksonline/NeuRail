using System.Collections.Concurrent;
using Bunit;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Components;
using NeuRail.Web.Client.Pages;
using NeuRail.Web.Client.Tests.TestDoubles;
using Microsoft.AspNetCore.Components;
using MudBlazor;
using MudBlazor.Extensions;

namespace NeuRail.Web.Client.Tests.Pages;

/// <summary>
/// The Projects landing page (R1.13, Q10): tiles or a list, pages, search, Add New, rename and delete, plus the
/// behaviour every API page shares through <see cref="ApiPageBase"/>.
/// </summary>
public sealed class ProjectsTests : ClientTestContext
{
    [Fact]
    public void Render_Prerendering_ShowsLoadingAndCallsNothing()
    {
        SetRendererInfo(new RendererInfo("Static", isInteractive: false));

        var cut = RenderProjects();

        Assert.NotNull(cut.Find("#loading"));
        Assert.Empty(Api.Calls);
    }

    [Fact]
    public void Render_NoProjects_InvitesToAddOne()
    {
        var cut = RenderProjects();

        Assert.Equal("No projects yet. Press Add New to create one.", cut.Find("#empty").TextContent);
        Assert.Empty(cut.FindAll("#pages"));
    }

    [Fact]
    public void Render_Projects_ShowsTilesWithNameDescriptionLinkWidgetsAndColour()
    {
        var project = Api.AddProject("Hello World", "First try", [new("flowchemy.llm-chat", "LLM Chat", "SmartToy")]);

        var cut = RenderProjects();

        var tile = Assert.Single(cut.FindAll("#tiles .tile"));
        Assert.Contains("Hello World", tile.TextContent, StringComparison.Ordinal);
        Assert.Contains("First try", tile.TextContent, StringComparison.Ordinal);
        Assert.Equal($"projects/{project.Id}", tile.QuerySelector("a.tile-link")?.GetAttribute("href"));
        Assert.Equal("LLM Chat", tile.QuerySelector(".widget-icon svg title")?.TextContent);
        Assert.Contains($"accent-{Projects.AccentOf(project)}", tile.ClassList);
        Assert.Equal("Rename Hello World", tile.QuerySelector($"#rename-{project.Id}")?.GetAttribute("aria-label"));
    }

    [Fact]
    public void Render_ListPreference_ShowsATableRowPerProject()
    {
        Preferences.Initialize(PreferencesDto.Default with { ProjectView = ListView.List });
        var project = Api.AddProject("Hello World");

        var cut = RenderProjects();

        var row = Assert.Single(cut.FindAll("#list tbody tr"));
        Assert.Equal($"projects/{project.Id}", row.QuerySelector("a")?.GetAttribute("href"));
        Assert.Empty(cut.FindAll("#tiles"));
        Assert.Equal("true", cut.Find("#view-list").GetAttribute("aria-pressed"));
    }

    [Fact]
    public void View_SwitchedToList_ShowsTheTableAndSavesTheChoice()
    {
        Api.AddProject("Hello World");
        var cut = RenderProjects();

        cut.On("#view-list", each => each.Click());

        Assert.NotNull(cut.Find("#list"));
        Assert.Equal("false", cut.Find("#view-tiles").GetAttribute("aria-pressed"));
        Assert.Equal(ListView.List, Assert.Single(Api.SavedPreferences).ProjectView);
        Assert.Equal(ListView.List, Preferences.Current.ProjectView);
    }

    [Fact]
    public void View_SaveFails_KeepsTheViewAndShowsTheMessage()
    {
        Api.FailWith(nameof(INeuRailApi.SavePreferencesAsync), new ApiException("NeuRail can't reach the server.", ApiException.Unreachable));
        Api.AddProject("Hello World");
        var cut = RenderProjects();

        cut.On("#view-list", each => each.Click());

        Assert.NotNull(cut.Find("#list"));
        Assert.Equal("NeuRail can't reach the server.", cut.Find("#error").TextContent.Trim());
    }

    [Fact]
    public async Task Search_Text_ListsOnlyMatchesFromPageOne()
    {
        Api.AddProject("Report draft");
        Api.AddProject("Summary");
        var cut = RenderProjects();

        await SearchAsync(cut, "report");

        Assert.Equal("GetProjects report|1|6", Api.Calls[^1]);
        Assert.Contains("Report draft", Assert.Single(cut.FindAll(".project")).TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Search_NoMatch_SaysSo()
    {
        Api.AddProject("Summary");
        var cut = RenderProjects();

        await SearchAsync(cut, "nothing");

        Assert.Equal("No project matches the search.", cut.Find("#empty").TextContent);
    }

    [Fact]
    public void Search_OlderAnswerArrivesLast_ShowsTheNewest()
    {
        var answers = new ConcurrentQueue<TaskCompletionSource<ProjectPageDto>>();
        Api.ProjectsAnswer = (_, _) =>
        {
            var answer = new TaskCompletionSource<ProjectPageDto>();
            answers.Enqueue(answer);
            return answer.Task;
        };
        var cut = RenderProjects();
        Assert.True(answers.TryDequeue(out var initial));
        initial.SetResult(FakeNeuRailApi.PageOf([]));
        var search = SearchField(cut);
        _ = cut.InvokeAsync(() => search.Instance.ValueChanged.InvokeAsync("a"));
        _ = cut.InvokeAsync(() => search.Instance.ValueChanged.InvokeAsync("ab"));

        // The searches run on the renderer's dispatcher; wait until both requests are pending.
        Assert.True(SpinWait.SpinUntil(() => answers.Count == 2, TimeSpan.FromSeconds(5)));
        Assert.True(answers.TryDequeue(out var older));
        Assert.True(answers.TryDequeue(out var newer));

        newer.SetResult(FakeNeuRailApi.PageOf([new ProjectDto(Api.NextId(), "Newest", null, FakeNeuRailApi.Now, FakeNeuRailApi.Now, [])]));
        older.SetResult(FakeNeuRailApi.PageOf([new ProjectDto(Api.NextId(), "Stale", null, FakeNeuRailApi.Now, FakeNeuRailApi.Now, [])]));

        cut.WaitForAssertion(() => Assert.Contains("Newest", Assert.Single(cut.FindAll(".project")).TextContent, StringComparison.Ordinal));
    }

    [Fact]
    public void Busy_OverlappingCalls_StaysUntilTheLastEndsAndKeepsAnEarlierError()
    {
        var answers = new ConcurrentQueue<TaskCompletionSource<ProjectPageDto>>();
        Api.ProjectsAnswer = (_, _) =>
        {
            var answer = new TaskCompletionSource<ProjectPageDto>();
            answers.Enqueue(answer);
            return answer.Task;
        };
        var cut = RenderProjects();
        Assert.True(answers.TryDequeue(out var initial));
        initial.SetResult(FakeNeuRailApi.PageOf([]));
        var search = SearchField(cut);
        _ = cut.InvokeAsync(() => search.Instance.ValueChanged.InvokeAsync("a"));
        _ = cut.InvokeAsync(() => search.Instance.ValueChanged.InvokeAsync("ab"));
        Assert.True(SpinWait.SpinUntil(() => answers.Count == 2, TimeSpan.FromSeconds(5)));
        Assert.True(answers.TryDequeue(out var older));
        Assert.True(answers.TryDequeue(out var newer));

        // The older call fails while the newer one still runs: the page stays busy and shows the failure.
        older.SetException(new ApiException("NeuRail can't reach the server.", ApiException.Unreachable));
        cut.WaitForAssertion(() => Assert.Contains("can't reach the server", cut.Markup, StringComparison.Ordinal));
        Assert.True(cut.Find("#add button").HasAttribute("disabled"));

        // The newer call started after the failure was cleared, so its end leaves the failure shown, and only now is
        // the page no longer busy.
        newer.SetResult(FakeNeuRailApi.PageOf([]));
        cut.WaitForAssertion(() => Assert.False(cut.Find("#add button").HasAttribute("disabled")));
        Assert.Contains("can't reach the server", cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Pages_MoreThanOnePage_ShowTheRange()
    {
        AddProjects(8);

        var cut = RenderProjects();

        Assert.Equal(6, cut.FindAll(".project").Count);
        Assert.Equal("Items 1 to 6 of 8", cut.Find("#range").TextContent);
        Assert.Equal(2, cut.FindComponent<MudPagination>().Instance.GetState(x => x.Count));
    }

    [Fact]
    public async Task Pages_NextPage_ShowsTheRest()
    {
        AddProjects(8);
        var cut = RenderProjects();

        var pagination = cut.FindComponent<MudPagination>();
        await cut.InvokeAsync(() => pagination.Instance.SelectedChanged.InvokeAsync(2));

        Assert.Equal("GetProjects |2|6", Api.Calls[^1]);
        Assert.Equal(2, cut.FindAll(".project").Count);
        Assert.Equal("Items 7 to 8 of 8", cut.Find("#range").TextContent);
    }

    [Fact]
    public async Task Pages_SearchFromALaterPage_StartsAtPageOne()
    {
        AddProjects(8);
        var cut = RenderProjects();
        var pagination = cut.FindComponent<MudPagination>();
        await cut.InvokeAsync(() => pagination.Instance.SelectedChanged.InvokeAsync(2));

        await SearchAsync(cut, "Project");

        Assert.Equal("GetProjects Project|1|6", Api.Calls[^1]);
    }

    [Fact]
    public void Pages_AlwaysSix_AndNoPageSizeChoice()
    {
        AddProjects(8);

        var cut = RenderProjects();

        Assert.Equal($"GetProjects |1|{Projects.PageSize}", Assert.Single(Api.Calls));
        Assert.Equal(6, Projects.PageSize);
        Assert.Empty(cut.FindComponents<MudSelect<int>>());
    }

    [Fact]
    public async Task Search_Description_FindsTheProject()
    {
        Api.AddProject("Alpha", "The weekly report");
        Api.AddProject("Beta");
        var cut = RenderProjects();

        await SearchAsync(cut, "weekly");

        Assert.Contains("Alpha", Assert.Single(cut.FindAll(".project")).TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Search_Box_HasThePlaceholderTheLabelAndTheCtrlFHint()
    {
        var cut = RenderProjects();

        var input = cut.Find("input#search");
        Assert.Equal("Search name, description or category", input.GetAttribute("placeholder"));
        Assert.Equal("Search projects", input.GetAttribute("aria-label"));
        Assert.Equal("Ctrl+F", cut.Find("kbd.shortcut").TextContent);
        Assert.Equal("search", cut.FindComponent<FocusShortcut>().Instance.TargetId);
    }

    [Fact]
    public void Render_Category_IsShownOnTheTileAndInTheList()
    {
        Api.AddProject("Hello World", category: "Demos");
        Api.AddProject("Bare");
        var cut = RenderProjects();

        Assert.Equal(["Demos"], cut.FindAll("#tiles .category").Select(chip => chip.TextContent));
        cut.On("#view-list", each => each.Click());
        Assert.Equal(["Demos"], cut.FindAll("#list .category").Select(chip => chip.TextContent));
    }

    [Fact]
    public void Render_Updated_ShowsTheDayMonthYearAndTime()
    {
        var project = Api.AddProject("Hello World");
        var local = project.UpdatedAt.ToLocalTime();

        var cut = RenderProjects();

        Assert.Equal(
            string.Create(System.Globalization.CultureInfo.CurrentCulture, $"Updated {local:d MMM yyyy}, {local:t} by unknown"),
            cut.Find("#tiles .updated").TextContent);
    }

    [Fact]
    public void Add_Created_OpensTheNewProject()
    {
        var dialogs = RenderHosts();
        var cut = Render<Projects>();
        OpenAddMenu(cut);
        Popovers.On("#add-blank", each => each.Click());

        dialogs.On("#project-name", each => each.Input("  Hello World "));
        dialogs.On("#project-description", each => each.Change("First try"));
        dialogs.On("#project-category", each => each.Input(" Demos "));
        dialogs.On("#project-category", each => each.Blur());
        dialogs.On("#project-save", each => each.Click());

        cut.WaitForAssertion(() => Assert.Contains("CreateProject Hello World|First try|Demos", Api.Calls));
        var created = Assert.Single(Api.Projects);
        Assert.EndsWith($"projects/{created.Id}", Navigation.Uri, StringComparison.Ordinal);
    }

    [Fact]
    public void Add_EmptyName_CantBeCreated()
    {
        var dialogs = RenderHosts();
        var cut = Render<Projects>();
        OpenAddMenu(cut);
        Popovers.On("#add-blank", each => each.Click());

        dialogs.On("#project-name", each => each.Input("   "));

        Assert.True(dialogs.Find("#project-save").HasAttribute("disabled"));
    }

    [Fact]
    public void Add_Cancelled_CreatesNothing()
    {
        var dialogs = RenderHosts();
        var cut = Render<Projects>();
        OpenAddMenu(cut);
        Popovers.On("#add-blank", each => each.Click());

        dialogs.On("#project-cancel", each => each.Click());

        dialogs.WaitForAssertion(() => Assert.Empty(dialogs.FindAll("#project-name")));
        Assert.DoesNotContain(Api.Calls, call => call.StartsWith("CreateProject", StringComparison.Ordinal));
    }

    [Fact]
    public void Add_ServerRefuses_ShowsTheMessage()
    {
        Api.FailWith(nameof(INeuRailApi.CreateProjectAsync), new ApiException("Enter a name of 1 to 100 characters.", 400));
        var dialogs = RenderHosts();
        var cut = Render<Projects>();
        OpenAddMenu(cut);
        Popovers.On("#add-blank", each => each.Click());

        dialogs.On("#project-name", each => each.Input("x"));
        dialogs.On("#project-save", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal("Enter a name of 1 to 100 characters.", cut.Find("#error").TextContent.Trim()));
    }

    [Fact]
    public void Add_Opened_OffersBlankOrFromATemplate()
    {
        RenderHosts();
        var cut = Render<Projects>();

        OpenAddMenu(cut);

        Assert.Equal(["Blank project", "From a template"], Popovers.FindAll(".mud-menu-item").Select(item => item.TextContent.Trim()));
        Assert.Equal("marketplace", Popovers.Find("#add-template").GetAttribute("href"));
    }

    [Fact]
    public void Rename_Saved_UpdatesTheProject()
    {
        var project = Api.AddProject("Draft", "Old", category: "Demos");
        var dialogs = RenderHosts();
        var cut = Render<Projects>();
        cut.On($"#rename-{project.Id}", each => each.Click());

        Assert.Equal("Draft", dialogs.Find("#project-name").GetAttribute("value"));
        Assert.Equal("Demos", dialogs.Find("#project-category").GetAttribute("value"));
        dialogs.On("#project-name", each => each.Input("Final"));
        dialogs.On("#project-description", each => each.Change("  "));
        dialogs.On("#project-category", each => each.Input("Reports"));
        dialogs.On("#project-category", each => each.Blur());
        dialogs.On("#project-save", each => each.Click());

        cut.WaitForAssertion(() => Assert.Contains("Final", Assert.Single(cut.FindAll(".project")).TextContent, StringComparison.Ordinal));
        Assert.Contains("UpdateProject Final||Reports", Api.Calls);
    }

    [Fact]
    public void Rename_Cancelled_ChangesNothing()
    {
        var project = Api.AddProject("Draft");
        var dialogs = RenderHosts();
        var cut = Render<Projects>();
        cut.On($"#rename-{project.Id}", each => each.Click());

        dialogs.On("#project-cancel", each => each.Click());

        dialogs.WaitForAssertion(() => Assert.Empty(dialogs.FindAll("#project-name")));
        Assert.DoesNotContain(Api.Calls, call => call.StartsWith("UpdateProject", StringComparison.Ordinal));
    }

    [Fact]
    public void Delete_Confirmed_DeletesAndReloads()
    {
        var project = Api.AddProject("Doomed");
        var dialogs = RenderHosts();
        var cut = Render<Projects>();
        cut.On($"#delete-{project.Id}", each => each.Click());

        Assert.Contains("Delete \"Doomed\" with its workflows and files?", dialogs.Markup, StringComparison.Ordinal);
        Button(dialogs, "Delete").Click();

        cut.WaitForAssertion(() => Assert.Equal("No projects yet. Press Add New to create one.", cut.Find("#empty").TextContent));
        Assert.Contains($"DeleteProject {project.Id}", Api.Calls);
    }

    [Fact]
    public void Delete_Kept_DeletesNothing()
    {
        var project = Api.AddProject("Precious");
        var dialogs = RenderHosts();
        var cut = Render<Projects>();
        cut.On($"#delete-{project.Id}", each => each.Click());

        Button(dialogs, "Keep").Click();

        dialogs.WaitForAssertion(() => Assert.DoesNotContain("Precious", dialogs.Markup, StringComparison.Ordinal));
        Assert.DoesNotContain(Api.Calls, call => call.StartsWith("DeleteProject", StringComparison.Ordinal));
        Assert.Single(cut.FindAll(".project"));
    }

    [Fact]
    public async Task Delete_LastOnItsPage_ShowsTheLastPageLeft()
    {
        AddProjects(7);
        var dialogs = RenderHosts();
        var cut = Render<Projects>();
        var pagination = cut.FindComponent<MudPagination>();
        await cut.InvokeAsync(() => pagination.Instance.SelectedChanged.InvokeAsync(2));
        var last = Assert.Single(cut.FindAll(".project"));

        cut.On($"#{last.QuerySelector("[id^=delete-]")!.Id}", each => each.Click());
        Button(dialogs, "Delete").Click();

        cut.WaitForAssertion(() => Assert.Equal("Items 1 to 6 of 6", cut.Find("#range").TextContent));
        Assert.Equal("GetProjects |2|6", Api.Calls[^1]);
    }

    [Fact]
    public void Load_SessionExpired_LoadsTheSignInPage()
    {
        Api.FailWith(nameof(INeuRailApi.GetProjectsAsync), new ApiException("Unauthorized", ApiException.Unauthorized));
        Navigation.NavigateTo("projects?view=all");

        RenderProjects();

        var navigation = Navigation.History.First();
        Assert.EndsWith("account/login?ReturnUrl=%2Fprojects%3Fview%3Dall", navigation.Uri, StringComparison.Ordinal);
        Assert.True(navigation.Options.ForceLoad);
    }

    [Fact]
    public void Load_ServerUnreachable_ShowsTheMessageInsteadOfLoading()
    {
        Api.FailWith(nameof(INeuRailApi.GetProjectsAsync), new ApiException("NeuRail can't reach the server.", ApiException.Unreachable));

        var cut = RenderProjects();

        Assert.Equal("NeuRail can't reach the server.", cut.Find("#error").TextContent.Trim());
        Assert.Empty(cut.FindAll("#loading"));
    }

    [Fact]
    public async Task Dispose_DuringALoad_CancelsTheCallQuietly()
    {
        var started = new TaskCompletionSource();
        Task? pending = null;
        Api.ProjectsAnswer = (_, token) =>
        {
            started.SetResult();
            pending = Task.Delay(Timeout.Infinite, token);
            return pending.ContinueWith(_ => FakeNeuRailApi.PageOf([]), TaskScheduler.Default);
        };
        var cut = RenderProjects();
        await started.Task;

        await DisposeComponentsAsync();
        await cut.InvokeAsync(() => { });

        Assert.True(Api.Tokens[^1].IsCancellationRequested);
        Assert.True(pending!.IsCanceled);
    }

    [Fact]
    public void AccentOf_AnyProject_IsStableAndOneOfTheColours()
    {
        var accents = Enumerable.Range(0, 50).Select(_ => Projects.AccentOf(Api.AddProject("p"))).ToList();

        Assert.All(accents, accent => Assert.InRange(accent, 0, Projects.AccentCount - 1));
        Assert.True(accents.Distinct().Count() > 1);
        Assert.Equal(Projects.AccentOf(Api.Projects[0]), Projects.AccentOf(Api.Projects[0] with { Name = "renamed" }));
    }

    private static IRenderedComponent<MudTextField<string>> SearchField(IRenderedComponent<Projects> cut) =>
        cut.FindComponents<MudTextField<string>>().First(field => field.Instance.Placeholder == "Search name, description or category");

    private static Task SearchAsync(IRenderedComponent<Projects> cut, string text)
    {
        var search = SearchField(cut);
        return cut.InvokeAsync(() => search.Instance.ValueChanged.InvokeAsync(text));
    }

    private IRenderedComponent<Projects> RenderProjects()
    {
        Render<MudPopoverProvider>();
        return Render<Projects>();
    }

    private void AddProjects(int count)
    {
        for (var i = 1; i <= count; i++)
        {
            Api.AddProject($"Project {i}");
        }
    }

    // Add New is a menu: the click opens Blank project and From a template.
    // The click returns before the menu renders its items, so wait for them.
    private void OpenAddMenu(IRenderedComponent<Projects> cut)
    {
        cut.On("#add button", each => each.Click());
        Popovers.WaitForElement("#add-template");
    }

    [Fact]
    public void Render_Project_SaysWhoChangedItLast()
    {
        // R4.11: the name comes from the server, which resolves it only for users of the caller's workspace.
        var project = Api.AddProject("Hello World");
        Api.Projects[Api.Projects.IndexOf(project)] = project with { UpdatedBy = "maya" };

        var cut = RenderProjects();

        Assert.EndsWith(" by maya", cut.Find("#tiles .updated").TextContent.Trim(), StringComparison.Ordinal);
        Assert.Equal("unknown", Projects.Who(" "));
    }
}
