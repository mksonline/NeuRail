using Bunit;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Components;
using NeuRail.Web.Client.Tests.TestDoubles;
using ToolsPage = NeuRail.Web.Client.Pages.Tools;

namespace NeuRail.Web.Client.Tests.Pages;

/// <summary>
/// The Tools page (Q14, DEC-033): the server's tool status, the interpreters, tiles for each tool, and the
/// administrator's add, edit, Test run and delete; members only read.
/// </summary>
public sealed class ToolsTests : ClientTestContext
{
    [Fact]
    public void Render_NoTools_InvitesTheAdministratorToAddOne()
    {
        var cut = Render<ToolsPage>();

        Assert.Equal("No tools yet. Press Add tool to write one.", cut.Find("#empty").TextContent.Trim());
        Assert.Contains("Python 3.12.6", cut.Find("#python-status").TextContent, StringComparison.Ordinal);
        Assert.Contains("PowerShell 7 isn't installed", cut.Find("#pwsh-status").TextContent, StringComparison.Ordinal);
        Assert.NotNull(cut.Find("#add-tool"));
    }

    [Fact]
    public void Render_Member_ReadsOnly()
    {
        Api.ToolsStatus = Api.ToolsStatus with { IsAdministrator = false };
        var tool = AddTool();

        var cut = Render<ToolsPage>();

        Assert.Empty(cut.FindAll("#add-tool"));
        Assert.Empty(cut.FindAll($"#delete-{tool.Id}"));
        Assert.Equal("Count", cut.Find($"#tool-{tool.Id} .name").TextContent);
    }

    [Theory]
    [InlineData(false, true, false, "#tools-off")]
    [InlineData(true, false, false, "#no-isolation")]
    [InlineData(true, false, true, "#no-isolation")]
    public void Render_ServerStatus_WarnsWhatRefusesToRun(bool enabled, bool isolation, bool allowWithout, string warning)
    {
        Api.ToolsStatus = new ToolsStatusDto(enabled, isolation, allowWithout, true, null, "7.4.6");

        var cut = Render<ToolsPage>();

        Assert.NotNull(cut.Find(warning));
        Assert.Contains("Python 3 isn't installed", cut.Find("#python-status").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Add_Tool_SendsTheDeclarationsAndListsIt()
    {
        var dialogs = RenderHosts();
        var cut = Render<ToolsPage>();
        cut.On("#add-tool", each => each.Click());

        dialogs.On("#tool-name", each => each.Input("Count"));
        dialogs.On("#tool-inputs", each => each.Input("text: The text\ntone"));
        dialogs.On("#tool-environment", each => each.Input("OPENAI_KEY = OpenAIKey"));
        dialogs.On("#tool-save", each => each.Click());

        cut.WaitForAssertion(() => Assert.Contains("CreateTool Count", Api.Calls));
        var tool = Assert.Single(Api.Tools);
        Assert.Equal([new ToolPortDto("text", "The text"), new ToolPortDto("tone")], tool.Inputs);
        Assert.Equal("OpenAIKey", tool.Environment["OPENAI_KEY"]);
        cut.WaitForAssertion(() => Assert.Single(cut.FindAll(".tool")));
    }

    [Fact]
    public void Add_OnlyReadsTurnedOn_IsSentAndShown()
    {
        var dialogs = RenderHosts();
        var cut = Render<ToolsPage>();
        cut.On("#add-tool", each => each.Click());

        dialogs.On("#tool-name", each => each.Input("Count"));
        dialogs.On("#tool-only-reads", each => each.Change(true));
        dialogs.On("#tool-save", each => each.Click());

        cut.WaitForAssertion(() => Assert.True(Assert.Single(Api.Tools).OnlyReads));
        cut.WaitForAssertion(() => Assert.Contains("Only reads", cut.Find(".tool").TextContent, StringComparison.Ordinal));
    }

    [Fact]
    public void Render_ToolThatDoesntSay_MayChangeSomething()
    {
        AddTool();

        Assert.Contains("May change something", Render<ToolsPage>().Find(".tool").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Edit_SaveThenTestRun_ShowsTheOutputs()
    {
        var tool = AddTool();
        var dialogs = RenderHosts();
        var cut = Render<ToolsPage>();
        cut.On($"#edit-{tool.Id}", each => each.Click());

        dialogs.On("#tool-description", each => each.Input("Counts words"));
        dialogs.On("#tool-save", each => each.Click());
        cut.WaitForAssertion(() => Assert.Contains($"UpdateTool {tool.Id}", Api.Calls));
        dialogs.On("#sample-text", each => each.Input("one two three"));
        dialogs.On("#tool-test", each => each.Click());

        dialogs.WaitForAssertion(() => Assert.Contains("result:", dialogs.Find("#tool-test-result").TextContent, StringComparison.Ordinal));
        Assert.Contains("3", dialogs.Find("#tool-test-result").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Edit_TestRunFails_ShowsTheMessageAndAdvice()
    {
        var tool = AddTool();
        Api.ToolTestResult = new ToolTestResultDto(false, new Dictionary<string, string>(), "Tools are turned off.", "Turn them on.");
        var dialogs = RenderHosts();
        var cut = Render<ToolsPage>();
        cut.On($"#edit-{tool.Id}", each => each.Click());

        dialogs.On("#tool-test", each => each.Click());

        dialogs.WaitForAssertion(() => Assert.Contains("Tools are turned off.", dialogs.Find("#tool-test-result").TextContent, StringComparison.Ordinal));
        Assert.Contains("Turn them on.", dialogs.Find("#tool-test-result").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Open_AsMember_ShowsTheScriptReadOnly()
    {
        Api.ToolsStatus = Api.ToolsStatus with { IsAdministrator = false };
        var tool = AddTool();
        var dialogs = RenderHosts();
        var cut = Render<ToolsPage>();

        cut.On($"#tool-{tool.Id} .name", each => each.Click());

        Assert.NotNull(dialogs.Find("#tool-read-only"));
        Assert.Empty(dialogs.FindAll("#tool-save"));
        Assert.Equal("Close", dialogs.Find("#tool-cancel").TextContent.Trim());
    }

    [Fact]
    public void Delete_Confirmed_NamesTheProjectsAndDeletes()
    {
        var tool = AddTool();
        var dialogs = RenderHosts();
        var cut = Render<ToolsPage>();

        cut.On($"#delete-{tool.Id}", each => each.Click());
        dialogs.WaitForAssertion(() => Assert.Contains("Delete \"Count\"?", dialogs.Markup, StringComparison.Ordinal));
        dialogs.On(screen => screen.FindAll("button").Single(button => button.TextContent.Trim() == "Delete").Click());

        cut.WaitForAssertion(() => Assert.Contains($"DeleteTool {tool.Id}", Api.Calls));
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#empty")));
    }

    [Fact]
    public void ParseAndFormatPorts_RoundTrip()
    {
        var ports = ToolDialog.ParsePorts(" text : The text \r\n\n tone ");

        Assert.Equal([new ToolPortDto("text", "The text"), new ToolPortDto("tone")], ports);
        Assert.Equal("text: The text\ntone", ToolDialog.FormatPorts(ports));
        Assert.Equal(new ToolPortDto("a"), Assert.Single(ToolDialog.ParsePorts("a:")));
    }

    [Fact]
    public void ParseEnvironment_LineWithoutEquals_MapsToAnEmptyKey()
    {
        var environment = ToolDialog.ParseEnvironment("A = One\nB\n");

        Assert.Equal(new Dictionary<string, string> { ["A"] = "One", ["B"] = string.Empty }, environment);
    }

    private ToolDto AddTool()
    {
        var tool = new ToolDto(
            Guid.NewGuid(), "Count", null, ToolLanguage.Python, "print(1)", [new ToolPortDto("text")], [new ToolPortDto("result")],
            new Dictionary<string, string>(), 30, false, "HASH", DateTime.UnixEpoch, DateTime.UnixEpoch);
        Api.Tools.Add(tool);
        return tool;
    }
}
