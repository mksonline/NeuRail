using Bunit;
using NeuRail.Core.Runs;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Editor;
using NeuRail.Web.Client.Tests.TestDoubles;

namespace NeuRail.Web.Client.Tests.Editor;

/// <summary>The Live Terminal (R3.3): kinds and indents, Simple and Developer, and the toolbar's keyboard path.</summary>
public sealed class LiveTerminalTests : ClientTestContext
{
    private static readonly ConsoleEntry[] Lines =
    [
        new(1, null, RunLevel.Info, "Run started.") { Kind = LineKind.Run },
        new(2, "chat", RunLevel.Info, "Chat started.") { Kind = LineKind.Start, Indent = 1 },
        new(3, "chat", RunLevel.Info, "Chat · Query: Ran a query.") { Kind = LineKind.Query, Indent = 2, Details = new Dictionary<string, string> { ["sql"] = "SELECT @p1" } },
        new(4, "chat", RunLevel.Info, "Chat · Info: Context pack.") { Kind = LineKind.Info, Indent = 2, DeveloperOnly = true },
        new(5, "chat", RunLevel.Error, "Chat failed: boom") { Kind = LineKind.Fail, Indent = 1 },
    ];

    [Fact]
    public void Simple_ShowsEachKindIndentedWithoutDetails()
    {
        var cut = Render<LiveTerminal>(p => p.Add(t => t.Lines, Lines));

        var items = cut.FindAll("#console li");
        Assert.Equal(["run", "start", "query", "fail"], items.Select(item => item.GetAttribute("data-kind")));
        Assert.Contains("--indent: 2", items[2].GetAttribute("style"), StringComparison.Ordinal);
        Assert.Contains("error", items[3].ClassName, StringComparison.Ordinal);
        Assert.Empty(cut.FindAll(".trace-details"));
        Assert.Equal("Not running.", cut.Find("#pause-state").TextContent);
        Assert.All(cut.FindAll("button.tool"), button => Assert.True(button.HasAttribute("disabled")));
    }

    [Fact]
    public void Paused_WidgetEdited_OffersContinueWithMyEdits()
    {
        var cut = Render<LiveTerminal>(p => p.Add(t => t.Lines, Lines).Add(t => t.Paused, new RunPaused("llm", "before")).Add(t => t.HasEdits, true));

        Assert.Equal("Continue with my edits", cut.Find("#pause-continue").TextContent.Trim());
        cut.Render(p => p.Add(t => t.HasEdits, false));
        Assert.Equal("Continue", cut.Find("#pause-continue").TextContent.Trim());
    }

    [Fact]
    public void Developer_AddsDetailsAndDeveloperLines()
    {
        var developer = false;
        var cut = Render<LiveTerminal>(p => p.Add(t => t.Lines, Lines).Add(t => t.DeveloperChanged, value => developer = value));
        cut.On("#detail-developer", each => each.Click());
        Assert.True(developer);

        cut.Render(p => p.Add(t => t.Developer, true));

        Assert.Equal(5, cut.FindAll("#console li").Count);
        Assert.Equal("SELECT @p1", cut.Find(".trace-detail pre").TextContent);
        Assert.Equal("true", cut.Find("#detail-developer").GetAttribute("aria-checked"));
    }

    [Fact]
    public void Paused_EnablesTheToolbarAndFocusesContinue()
    {
        var commands = new List<RunCommand>();
        var cut = Render<LiveTerminal>(p => p.Add(t => t.Lines, Lines).Add(t => t.IsRunning, true)
            .Add(t => t.Paused, new RunPaused("chat", "before") { Item = 1 }).Add(t => t.LabelOf, id => "Chat")
            .Add(t => t.OnControl, command => commands.Add(command)));

        Assert.Equal("Paused before Chat, item 2.", cut.Find("#pause-state").TextContent);
        JSInterop.VerifyFocusAsyncInvoke();
        cut.On("#pause-step", each => each.Click());
        cut.On("#pause-continue", each => each.Click());
        Assert.Equal([RunCommand.Step, RunCommand.Continue], commands);
    }

    [Fact]
    public void Idle_WithOpenProblems_ListsOneLineEachWithItsAdvice()
    {
        // R4.14: with nothing running the terminal lists what the cards and fields show.
        IReadOnlyList<NeuRail.Web.Client.Api.CheckIssueDto> problems =
        [
            new("llm", NeuRail.Core.Validation.ValidationIssue.Error("FCH3004", "\"Model\" is required.", "Set it in the widget.")) { Property = "model" },
            new(null, NeuRail.Core.Validation.ValidationIssue.Warning("FCH4007", "Too many widgets.")),
        ];
        string? shown = null;

        var cut = Render<LiveTerminal>(p => p.Add(t => t.Lines, []).Add(t => t.Problems, problems).Add(t => t.LabelOf, id => "LLM Chat")
            .Add(t => t.OnShowStep, id => shown = id));

        Assert.Equal("Not running. 2 open problems.", cut.Find("#pause-state").TextContent);
        var lines = cut.FindAll("#open-problems li");
        Assert.Equal(["LLM Chat: FCH3004: \"Model\" is required. Set it in the widget.", "FCH4007: Too many widgets."], lines.Select(line => line.TextContent.Trim()));
        Assert.Contains("error", lines[0].ClassName, StringComparison.Ordinal);
        Assert.Contains("warning", lines[1].ClassName, StringComparison.Ordinal);
        cut.On(screen => screen.FindAll("#open-problems li")[0].QuerySelector("button")!.Click());
        Assert.Equal("llm", shown);
    }

    [Fact]
    public void Running_WithOpenProblems_ShowsTheRunOnly()
    {
        IReadOnlyList<NeuRail.Web.Client.Api.CheckIssueDto> problems = [new(null, NeuRail.Core.Validation.ValidationIssue.Warning("FCH4007", "Too many widgets."))];

        var cut = Render<LiveTerminal>(p => p.Add(t => t.Lines, Lines).Add(t => t.Problems, problems).Add(t => t.IsRunning, true));

        Assert.Empty(cut.FindAll("#open-problems"));
        Assert.Equal("Running.", cut.Find("#pause-state").TextContent);
        Assert.Equal("Not running. 1 open problem.", LiveTerminal.IdleText(1));
    }
}
