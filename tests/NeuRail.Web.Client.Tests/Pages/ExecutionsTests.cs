using Bunit;
using NeuRail.Core.Runs;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Pages;
using NeuRail.Web.Client.Tests.TestDoubles;
using MudBlazor;

namespace NeuRail.Web.Client.Tests.Pages;

/// <summary>Executions (R1.41, demo step 17): every stored run, filters, open, compare and delete.</summary>
public sealed class ExecutionsTests : ClientTestContext
{
    private readonly ProjectDto _project;

    public ExecutionsTests() => _project = Api.AddProject("Hello World");

    [Fact]
    public void Render_NoRuns_SaysWhereRunsComeFrom()
    {
        var cut = RenderPage();

        Assert.Equal("No runs yet. Run a workflow on its project page: every run is listed here.", cut.Find("#empty").TextContent.Trim());
    }

    [Fact]
    public void Render_Runs_ListsThemNewestFirstWithOpenLinks()
    {
        var older = Api.AddRun(_project, RunStatus.Failed);
        var newer = Api.AddRun(_project, startedAt: FakeNeuRailApi.Now.AddHours(1));

        var cut = RenderPage();

        var rows = cut.FindAll("#runs tbody tr");
        Assert.Equal([$"run-{newer.Run.Id}", $"run-{older.Run.Id}"], rows.Select(row => row.Id));
        Assert.Contains("It failed.", rows[1].TextContent, StringComparison.Ordinal);
        Assert.Equal($"projects/{_project.Id}?run={newer.Run.Id}", rows[0].QuerySelector("a[aria-label='Replay in the terminal']")!.GetAttribute("href"));
        Assert.Contains("GetRuns ||", string.Join(' ', Api.Calls), StringComparison.Ordinal);
    }

    [Fact]
    public void Compare_TwoRunsOfOneWorkflowPicked_LinksToTheComparison()
    {
        var older = Api.AddRun(_project);
        var newer = Api.AddRun(_project, startedAt: FakeNeuRailApi.Now.AddHours(1));
        var cut = RenderPage();
        Assert.True(cut.Find("#compare").HasAttribute("disabled"));

        for (var index = 0; index < cut.FindAll("#runs tbody input[type=checkbox]").Count; index++)
        {
            cut.On(screen => screen.FindAll("#runs tbody input[type=checkbox]")[index].Change(true));
        }

        cut.WaitForAssertion(() => Assert.Equal($"projects/{_project.Id}?run={newer.Run.Id}&compare={older.Run.Id}", cut.Find("#compare").GetAttribute("href")));
    }

    [Fact]
    public void Delete_Confirmed_DeletesTheRun()
    {
        var run = Api.AddRun(_project);
        var dialogs = RenderHosts();
        var cut = Render<Executions>();
        cut.On("button[aria-label='Delete this run']", each => each.Click());

        ClickButton(dialogs, "Delete");

        cut.WaitForAssertion(() => Assert.Contains($"DeleteRun {run.Run.Id}", Api.Calls));
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#empty")));
    }

    [Fact]
    public async Task Filters_StatusWithoutMatches_SaysSoAndAsksTheServer()
    {
        Api.AddRun(_project);
        var cut = RenderPage();

        await cut.InvokeAsync(() => cut.FindComponent<MudSelect<RunStatus?>>().Instance.ValueChanged.InvokeAsync(RunStatus.Failed));

        cut.WaitForAssertion(() => Assert.Equal("No runs match the filters.", cut.Find("#empty").TextContent.Trim()));
        Assert.Contains("GetRuns ||Failed|1", Api.Calls);
    }

    [Fact]
    public async Task Filters_Project_AsksForItsRuns()
    {
        Api.AddRun(_project);
        var cut = RenderPage();

        await cut.InvokeAsync(() => cut.FindComponent<MudSelect<Guid?>>().Instance.ValueChanged.InvokeAsync(_project.Id));

        cut.WaitForAssertion(() => Assert.Contains($"GetRuns {_project.Id}|||1", Api.Calls));
        Assert.Single(cut.FindAll("#runs tbody tr"));
    }

    [Fact]
    public async Task DeleteOlder_DateChosenAndConfirmed_DeletesAndSaysHowMany()
    {
        Api.AddRun(_project, startedAt: new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var dialogs = RenderHosts();
        var cut = Render<Executions>();
        Assert.True(cut.Find("#delete-older").HasAttribute("disabled"));

        await cut.InvokeAsync(() => cut.FindComponent<MudDatePicker>().Instance.DateChanged.InvokeAsync(new DateTime(2026, 6, 1)));
        cut.On("#delete-older", each => each.Click());
        Assert.Contains("Delete every run that started before", dialogs.Markup, StringComparison.Ordinal);
        ClickButton(dialogs, "Delete");

        cut.WaitForAssertion(() => Assert.Equal(["Deleted 1 run."], SnackbarMessages));
        Assert.Empty(Api.StoredRuns);
    }

    [Fact]
    public async Task DeleteOlder_Kept_DeletesNothing()
    {
        Api.AddRun(_project);
        var dialogs = RenderHosts();
        var cut = Render<Executions>();
        await cut.InvokeAsync(() => cut.FindComponent<MudDatePicker>().Instance.DateChanged.InvokeAsync(new DateTime(2027, 1, 1)));

        cut.On("#delete-older", each => each.Click());
        ClickButton(dialogs, "Keep");

        dialogs.WaitForAssertion(() => Assert.DoesNotContain("Delete older runs", dialogs.Markup, StringComparison.Ordinal));
        Assert.Single(Api.StoredRuns);
    }

    [Fact]
    public void Load_ServerFails_ShowsTheMessage()
    {
        Api.FailWith(nameof(INeuRailApi.GetRunsAsync), new ApiException("The server answered 500.", 500));

        var cut = RenderPage();

        Assert.Equal("The server answered 500.", cut.Find("#error").TextContent.Trim());
    }

    private IRenderedComponent<Executions> RenderPage()
    {
        Render<MudPopoverProvider>();
        return Render<Executions>();
    }

    [Fact]
    public void Render_Runs_ShowWhoStartedEachAndTheHashOfWhatRan()
    {
        // R4.11: who started a run, whether they were an administrator, what triggered it, and the workflow's hash.
        var earlier = Api.AddRun(_project);
        var known = Api.AddRun(_project, startedAt: FakeNeuRailApi.Now.AddHours(1));
        var index = Api.StoredRuns.IndexOf(known);
        Api.StoredRuns[index] = known with
        {
            Run = known.Run with { StartedBy = "maya", StartedByAdministrator = true, Trigger = "editor", WorkflowHash = new string('a', 56) + "12345678" },
        };

        var cut = RenderPage();

        var cells = cut.FindAll("#runs tbody tr .started-by");
        Assert.Equal(["maya", "unknown"], cells.Select(cell => cell.TextContent.Trim()));
        Assert.Equal("An administrator, from the editor.", cells[0].GetAttribute("title"));
        Assert.False(cells[1].HasAttribute("title"));
        Assert.Equal("aaaaaaaa", Assert.Single(cut.FindAll("#runs code.hash")).TextContent);
        Assert.NotNull(earlier);
    }

    [Theory]
    [InlineData(true, "editor", "An administrator, from the editor.")]
    [InlineData(false, null, "A user.")]
    [InlineData(null, "editor", "Started from the editor.")]
    [InlineData(null, null, null)]
    public void StartedByTitle_SaysWhatIsKnown(bool? administrator, string? trigger, string? expected)
    {
        var run = Api.AddRun(_project).Run with { StartedByAdministrator = administrator, Trigger = trigger };

        Assert.Equal(expected, Executions.StartedByTitle(run));
    }

    [Theory]
    [InlineData(3, false, "version 3")]
    [InlineData(null, true, "unsaved changes")]
    [InlineData(null, false, null)]
    public void VersionText_SaysTheVersionTheRunUsed(int? number, bool unsaved, string? expected)
    {
        var run = Api.AddRun(_project).Run with { WorkflowVersion = number, UnsavedChanges = unsaved };

        Assert.Equal(expected, Executions.VersionText(run));
    }

    [Fact]
    public void List_ARunWithAVersion_ShowsItBesideTheWorkflow()
    {
        var added = Api.AddRun(_project);
        Api.StoredRuns[Api.StoredRuns.IndexOf(added)] = added with { Run = added.Run with { WorkflowVersion = 4 } };

        var cut = RenderPage();

        cut.WaitForAssertion(() => Assert.Equal("version 4", Assert.Single(cut.FindAll("#runs .version")).TextContent));
    }
}
