using System.Text.Json;
using NeuRail.Core.Data;
using NeuRail.Core.Runs;
using NeuRail.Core.Validation;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Components;
using NeuRail.Web.Client.Editor;
using NeuRail.Web.Client.Pages;
using NeuRail.Web.Client.Tests.Editor;
using NeuRail.Web.Client.Tests.TestDoubles;
using Bunit;
using Microsoft.AspNetCore.Components.Forms;

namespace NeuRail.Web.Client.Tests.Pages;

/// <summary>
/// M5 on the project page (demo steps 9 to 11 and 21): Run and the Step Inspector with Console, Step and Issues, Run this
/// step, and the settings menu's Import, Export and Duplicate.
/// </summary>
public sealed class ProjectRunTests : ClientTestContext
{
    private readonly ProjectDto _project;

    public ProjectRunTests()
    {
        _project = Api.AddProject("Hello World");
        Api.Workflows[_project.Id] = (1, EditorModelTests.HelloWorld());
        Api.RunEvents.Clear();
        Api.RunEvents.AddRange(
        [
            new RunStarted("run-1", "main"),
            new WidgetStarted("greeting"),
            new WidgetSucceeded("greeting", [new OutputPreview("text", "text", "Hello")], 4),
            new WidgetStarted("llm"),
            new WidgetSucceeded("llm", [new OutputPreview("response", "text", "ECHO: Hello")], 1500)
            {
                Inputs = [new InputPreview("prompt", null, "template", "prompt", "text", 5, "Hello")],
            },
            new ResultPublished("llm", "Greeting", "text", JsonSerializer.SerializeToElement("ECHO: Hello")),
            new IssueRaised("llm", ValidationIssue.Info(IssueCodes.OutputRepeatsInput, "LLM Chat's output only repeats its input.", "Pick a real model.")),
            new RunCompleted(RunStatus.Succeeded, [], 1600),
        ]);
    }

    [Fact]
    public void RunButton_Pressed_OpensTheInspectorInItsPlace()
    {
        var cut = RenderPage();

        cut.On("#run", each => each.Click());

        Assert.NotNull(cut.Find("#inspector"));
        Assert.Empty(cut.FindAll("#run"));
        Assert.Equal("Press Run to run the workflow as it is on the canvas, unsaved changes included.", cut.Find("#run-status").TextContent);
        cut.On("#inspector-close", each => each.Click());
        Assert.Empty(cut.FindAll("#inspector"));
        Assert.NotNull(cut.Find("#run"));
    }

    [Fact]
    public void Run_Pressed_SendsTheCanvasAndShowsTheResultConsoleAndStepStates()
    {
        var cut = RenderPage();
        cut.On("#run", each => each.Click());

        cut.On("#run-start", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal("Finished in 1.6 s.", cut.Find("#run-status").TextContent));
        var request = Assert.Single(Api.RunRequests);
        Assert.Equal((null, true, 4), (request.TargetWidgetId, request.UseCache, request.Document.Widgets.Count));
        Assert.Equal("ECHO: Hello", cut.Find(".result-text").TextContent);
        Assert.Contains("Greeting", cut.Find("#run-results").TextContent, StringComparison.Ordinal);
        Assert.Equal(9, cut.FindAll("#console li").Count);
        Assert.Contains("run-succeeded", cut.Find("[data-node=llm]").ClassName, StringComparison.Ordinal);
        Assert.DoesNotContain("run-", cut.Find("[data-node=tone]").ClassName, StringComparison.Ordinal);
        Assert.Contains("Issues (1)", cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Run_CacheSwitchedOff_AsksForAFreshRun()
    {
        var cut = RenderPage();
        cut.On("#run", each => each.Click());

        cut.On(".inspector-options input", each => each.Change(false));
        cut.On("#run-start", each => each.Click());

        cut.WaitForAssertion(() => Assert.False(Assert.Single(Api.RunRequests).UseCache));
    }

    [Fact]
    public void RunThisStep_OnTheSelectedWidget_RunsItWithCachedInputsAndShowsTheStep()
    {
        var cut = RenderPage();
        cut.On("#run", each => each.Click());
        cut.On(".inspector-options input", each => each.Change(false));
        cut.On("[data-node=llm]", each => each.Click());
        cut.On(screen => StepTab(screen).Click());
        Assert.Equal("LLM Chat", cut.Find("#step-title").TextContent);
        Assert.NotNull(cut.Find("#step-not-run"));

        cut.On("#run-step", each => each.Click());

        // The fake run reports no why (like a run stored before DEC-091): the step ran, without a reason.
        cut.WaitForAssertion(() => Assert.Equal("Ran.", cut.Find("#step-cache").TextContent));
        var request = Assert.Single(Api.RunRequests);
        Assert.Equal(("llm", true), (request.TargetWidgetId, request.UseCache));
        Assert.Contains("prompt from Greeting · prompt · text · 5 characters", cut.Find("[data-kind=input]").TextContent, StringComparison.Ordinal);
        Assert.Equal("ECHO: Hello", cut.Find("[data-kind=output] .preview").TextContent);
    }

    [Fact]
    public void RunThisStep_StepWithTokensAndAWhy_ShowsThemInTheInspector()
    {
        // DEC-091: the step's tokens and why it ran, in the widget's own words.
        var index = Api.RunEvents.FindIndex(runEvent => runEvent is WidgetSucceeded { WidgetId: "llm" });
        Api.RunEvents[index] = ((WidgetSucceeded)Api.RunEvents[index]) with
        {
            Usage = new ModelUsage(380, 32),
            Why = new StepWhy(StepWhyKind.Changed) { Changed = ["input:prompt"] },
        };
        var cut = RenderPage();
        cut.On("#run", each => each.Click());
        cut.On("[data-node=llm]", each => each.Click());
        cut.On(screen => StepTab(screen).Click());

        cut.On("#run-step", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal("Ran because the input Prompt changed.", cut.Find("#step-cache").TextContent));
        Assert.Equal("412 tokens (380 in, 32 out)", cut.Find("#step-tokens").TextContent);
    }

    [Fact]
    public void RunThisStep_FileOutput_OffersItsDownload()
    {
        // DEC-099: a file output links to the file kept in the workspace.
        var index = Api.RunEvents.FindIndex(runEvent => runEvent is WidgetSucceeded { WidgetId: "llm" });
        Api.RunEvents[index] = ((WidgetSucceeded)Api.RunEvents[index]) with
        {
            Outputs = [new OutputPreview("deckFile", "file", "steering-q3.pptx (2 KB)") { FileId = "3f2504e0-4f89-11d3-9a0c-0305e82c3301" }],
        };
        var cut = RenderPage();
        cut.On("#run", each => each.Click());
        cut.On("[data-node=llm]", each => each.Click());
        cut.On(screen => StepTab(screen).Click());

        cut.On("#run-step", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal(
            $"api/v1/projects/{_project.Id}/artifacts/3f2504e0-4f89-11d3-9a0c-0305e82c3301/download",
            cut.Find("[data-kind=output] a.download").GetAttribute("href")));
        Assert.True(cut.Find("[data-kind=output] a.download").HasAttribute("download"));
    }

    [Fact]
    public void RunThisStep_ATableNamesAPhoto_OffersItsDownload()
    {
        var index = Api.RunEvents.FindIndex(runEvent => runEvent is WidgetSucceeded { WidgetId: "llm" });
        Api.RunEvents[index] = ((WidgetSucceeded)Api.RunEvents[index]) with
        {
            Outputs = [new OutputPreview("joined", "table", "| photo |\n|---|\n| $store:HR/photos/101.jpg |\n| •••• |"), new OutputPreview("text", "text", "| $store:HR/photos/101.jpg |")],
        };
        var cut = RenderPage();
        cut.On("#run", each => each.Click());
        cut.On("[data-node=llm]", each => each.Click());
        cut.On(screen => StepTab(screen).Click());

        cut.On("#run-step", each => each.Click());

        // Only a table's own cell is a link; what a text says is text, and so is a masked place.
        cut.WaitForAssertion(() => Assert.Equal("api/v1/store-files?store=HR&path=photos%2F101.jpg", Assert.Single(cut.FindAll("[data-kind=output] .preview a")).GetAttribute("href")));
        Assert.True(cut.Find("[data-kind=output] .preview a").HasAttribute("download"));
        Assert.Contains("| •••• |", cut.Find("[data-kind=output] .preview").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void RunToHere_OnACard_RunsUpToItsWidgetAndMayReuseIt()
    {
        var cut = RenderPage();

        cut.On("[data-node=llm] .run-to-here", each => each.Click());

        cut.WaitForAssertion(() => Assert.Single(Api.RunRequests));
        var request = Api.RunRequests[0];
        Assert.Equal(("llm", true, true), (request.TargetWidgetId, request.RunToHere, request.UseCache));
    }

    [Fact]
    public void RunThisStep_FromTheInspector_DoesNotAskForRunToHere()
    {
        var cut = RenderPage();
        cut.On("#run", each => each.Click());
        cut.On("[data-node=llm]", each => each.Click());
        cut.On(screen => StepTab(screen).Click());

        cut.On("#run-step", each => each.Click());

        cut.WaitForAssertion(() => Assert.False(Assert.Single(Api.RunRequests).RunToHere));
    }

    [Fact]
    public void RunThisStep_QueryParameters_AreShownApartFromTheQuery()
    {
        var index = Api.RunEvents.FindIndex(runEvent => runEvent is WidgetSucceeded { WidgetId: "llm" });
        Api.RunEvents[index] = ((WidgetSucceeded)Api.RunEvents[index]) with { Parameters = [new ParameterPreview("@p1", "{{item}}", "x' OR 1=1 --")] };
        var cut = RenderPage();
        cut.On("#run", each => each.Click());
        cut.On("[data-node=llm]", each => each.Click());
        cut.On(screen => StepTab(screen).Click());

        cut.On("#run-step", each => each.Click());

        cut.WaitForAssertion(() => Assert.Contains("@p1 from {{item}}", cut.Find("[data-kind=parameter]").TextContent, StringComparison.Ordinal));
        Assert.Equal("x' OR 1=1 --", cut.Find("[data-kind=parameter] .preview").TextContent);
    }

    [Fact]
    public void StepTab_WidgetSelectedOnTheCanvas_ShowsItsStep()
    {
        var cut = RenderPage();
        cut.On("#run", each => each.Click());
        cut.On(screen => StepTab(screen).Click());

        cut.On("[data-node=llm]", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal("LLM Chat", cut.Find("#step-title").TextContent));
    }

    [Fact]
    public void StepTab_WidgetHeaderPressedWithoutMoving_ShowsItsStep()
    {
        var cut = RenderPage();
        cut.On("#run", each => each.Click());
        cut.On(screen => StepTab(screen).Click());

        cut.On(_ => cut.FindComponent<WorkflowCanvas>().Instance.NodeClicked("llm"));

        cut.WaitForAssertion(() => Assert.Equal("LLM Chat", cut.Find("#step-title").TextContent));
        Assert.Contains("selected", cut.Find("[data-node=llm]").ClassName, StringComparison.Ordinal);
    }

    [Fact]
    public void Console_LineOfAWidget_ShowsItsStep()
    {
        var cut = RenderPage();
        cut.On("#run", each => each.Click());
        cut.On("#run-start", each => each.Click());
        cut.WaitForAssertion(() => Assert.Contains("Finished", cut.Find("#run-status").TextContent, StringComparison.Ordinal));

        var label = Line(cut).TextContent[..^" finished in 4 ms.".Length];

        cut.On(screen => Line(screen).Click());

        cut.WaitForAssertion(() => Assert.Equal(label, cut.Find("#step-title").TextContent));
        Assert.Equal("4 ms", cut.FindAll("#step-facts dd")[1].TextContent);

        static AngleSharp.Dom.IElement Line(IRenderedComponent<ProjectPage> screen) =>
            screen.FindAll("#console button").Single(button => button.TextContent.EndsWith(" finished in 4 ms.", StringComparison.Ordinal));
    }

    [Fact]
    public void Console_Search_FiltersTheLines()
    {
        var cut = RenderPage();
        cut.On("#run", each => each.Click());
        cut.On("#run-start", each => each.Click());
        cut.WaitForAssertion(() => Assert.Contains("Finished", cut.Find("#run-status").TextContent, StringComparison.Ordinal));

        cut.On("#console-search", each => each.Input("cached"));
        cut.On("#console-search", each => each.Input("FCH6003"));

        cut.WaitForAssertion(() => Assert.Equal(["FCH6003: LLM Chat's output only repeats its input. Pick a real model."], cut.FindAll("#console li").Select(line => line.TextContent.Trim())));
    }

    [Fact]
    public void Issues_ShowStep_OpensTheWidgetsStep()
    {
        var cut = RenderPage();
        cut.On("#run", each => each.Click());
        cut.On("#run-start", each => each.Click());
        cut.WaitForAssertion(() => Assert.Contains("Finished", cut.Find("#run-status").TextContent, StringComparison.Ordinal));
        cut.On(screen => screen.FindAll(".mud-tab").Single(tab => tab.TextContent.Contains("Issues", StringComparison.Ordinal)).Click());
        Assert.Contains("FCH6003 · LLM Chat", cut.Find("#issues").TextContent, StringComparison.Ordinal);

        cut.On(screen => screen.FindAll("#issues button").Single(button => button.TextContent.Trim() == "Show step").Click());

        cut.WaitForAssertion(() => Assert.Equal("LLM Chat", cut.Find("#step-title").TextContent));
    }

    [Fact]
    public void Result_Copied_UsesTheClipboard()
    {
        RenderHosts();
        var cut = RenderPage();
        cut.On("#run", each => each.Click());
        cut.On("#run-start", each => each.Click());
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find(".result .copy")));

        cut.On(".result .copy", each => each.Click());

        JSInterop.VerifyInvoke("navigator.clipboard.writeText");
        Assert.Equal(["Copied."], SnackbarMessages);
    }

    [Fact]
    public void Result_ClipboardRefused_SaysHowToCopy()
    {
        JSInterop.SetupVoid("navigator.clipboard.writeText", _ => true).SetException(new Microsoft.JSInterop.JSException("Denied"));
        RenderHosts();
        var cut = RenderPage();
        cut.On("#run", each => each.Click());
        cut.On("#run-start", each => each.Click());
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find(".result .copy")));

        cut.On(".result .copy", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal(["The browser didn't allow copying. Select the text and copy it instead."], SnackbarMessages));
    }

    [Fact]
    public void Run_Cancelled_StopsTheRunOnTheServerAndSaysSo()
    {
        // Cancel is a stop sent to the run (R8.10, R8.11): closing its stream no longer ends it. The run's stream
        // then reports the end.
        var hold = new TaskCompletionSource();
        Api.RunHold = hold.Task;
        Api.RunEvents.RemoveRange(4, 4);
        var cut = RenderPage();
        cut.On("#run", each => each.Click());
        cut.On("#run-start", each => each.Click());
        cut.WaitForAssertion(() => Assert.Contains("run-running", cut.Find("[data-node=llm]").ClassName, StringComparison.Ordinal));

        cut.On("#run-cancel", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal("The run was cancelled.", cut.Find("#run-status").TextContent));
        Assert.DoesNotContain("run-running", cut.Find("[data-node=llm]").ClassName, StringComparison.Ordinal);
        Assert.Equal([("run-1", RunCommand.Stop)], Api.RunCommands);
    }

    [Fact]
    public void Run_StreamBreaksMidRun_CatchesUpFromWhereItLeftOffAndGoesOn()
    {
        // R8.13: the connection is lost after three events. The run went on on the server, so the page asks its log
        // for what came after the third and shows the run to its end, each event once.
        Api.RunBreaksAfter = 3;
        Api.RunLogs["run-1"] = [.. Api.RunEvents];
        var cut = RenderPage();
        cut.On("#run", each => each.Click());

        cut.On("#run-start", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal("Finished in 1.6 s.", cut.Find("#run-status").TextContent));
        Assert.Equal([("run-1", 3)], Api.Followed);
        Assert.Single(cut.FindAll(".result"));
        Assert.Contains("run-succeeded", cut.Find("[data-node=llm]").ClassName, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_WithARunOfMineStillGoing_FollowsItFromItsFirstEvent()
    {
        // R8.13: after a reload the page finds the user's run of this workflow and catches up, without a click.
        Api.ActiveRun = new ActiveRunDto("run-1", DateTime.UtcNow, null);
        Api.RunLogs["run-1"] = [.. Api.RunEvents];

        var cut = RenderPage();

        cut.WaitForAssertion(() => Assert.Equal("Finished in 1.6 s.", cut.Find("#run-status").TextContent));
        Assert.Equal([("run-1", 0)], Api.Followed);
        Assert.Empty(Api.RunRequests);
        Assert.Contains("run-succeeded", cut.Find("[data-node=llm]").ClassName, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_WithNoRunGoing_AsksOnceAndFollowsNothing()
    {
        var cut = RenderPage();

        cut.WaitForAssertion(() => Assert.Equal(1, Api.ActiveRunAsked));
        Assert.Empty(Api.Followed);
        Assert.Empty(Api.RunRequests);
        Assert.Empty(cut.FindAll("#run-status"));
    }

    [Fact]
    public void Run_StreamEndsEarly_SaysTheConnectionClosed()
    {
        Api.RunEvents.RemoveAt(Api.RunEvents.Count - 1);
        var cut = RenderPage();
        cut.On("#run", each => each.Click());

        cut.On("#run-start", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal("The run failed. See Issues.", cut.Find("#run-status").TextContent));
        Assert.Equal("The connection closed before the run finished. Run it again.", cut.FindAll("#console li")[^1].TextContent.Trim());
    }

    [Fact]
    public void Run_Refused_ShowsTheServersProblem()
    {
        Api.FailWith(nameof(IEditorApi.RunWorkflowAsync), new ApiException("Bad", 400, new Dictionary<string, string[]> { ["document"] = ["Send the workflow."] }));
        var cut = RenderPage();
        cut.On("#run", each => each.Click());

        cut.On("#run-start", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal("Send the workflow.", cut.FindAll("#console li")[^1].TextContent.Trim()));
    }

    [Fact]
    public void Run_SignedOut_GoesToSignIn()
    {
        Api.FailWith(nameof(IEditorApi.RunWorkflowAsync), new ApiException("Unauthorized", ApiException.Unauthorized));
        var cut = RenderPage();
        cut.On("#run", each => each.Click());

        cut.On("#run-start", each => each.Click());

        cut.WaitForAssertion(() => Assert.Contains("account/login", Navigation.Uri, StringComparison.Ordinal));
    }

    [Fact]
    public void Import_FileWithWarnings_ShowsTheReportThenImportsAnyway()
    {
        Api.ImportIssues.Add(ValidationIssue.Warning(IssueCodes.CredentialNotFound, "No credential named \"Local Ollama\".", "Create it.").AtPath("workflows[0].widgets[2].properties.credential") with { Line = 45, Column = 13 });
        var dialogs = RenderHosts();
        var cut = RenderPage();
        OpenMenu(cut);
        ClickMenuItem("Import");
        dialogs.WaitForAssertion(() => Assert.NotNull(dialogs.Find("#import-file")));

        dialogs.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("{ }", "hello.flowchemy.json"));
        dialogs.WaitForAssertion(() => Assert.Equal("hello.flowchemy.json", dialogs.Find("#import-name").TextContent));
        dialogs.On("#import", each => each.Click());

        dialogs.WaitForAssertion(() => Assert.Contains("warnings", dialogs.Find("#report-title").TextContent, StringComparison.Ordinal));
        Assert.Equal("FCH5001 · warning · line 45, col 13 · workflows[0].widgets[2].properties.credential", dialogs.Find("#report code").TextContent);
        dialogs.On("#import-anyway", each => each.Click());

        cut.WaitForAssertion(() => Assert.EndsWith($"/projects/{Api.Projects[^1].Id}", Navigation.Uri, StringComparison.Ordinal));
        Assert.Equal(["{ }", "{ }"], Api.Imports.Select(import => import.Text));
        Assert.Equal([false, true], Api.Imports.Select(import => import.ImportAnyway));
        Assert.Equal(["Imported as \"Imported\"."], SnackbarMessages);
    }

    [Fact]
    public void Import_FileWithOlderWidgets_SaysHowManyWereUpgraded()
    {
        // The file is stored upgraded, so opening it has nothing left to say: the import says it (R4.17).
        Api.ImportIssues.Add(ValidationIssue.Info(IssueCodes.WidgetMigrated, "Widget \"a\" is now flowchemy.brief, version 2.", "None needed."));
        Api.ImportIssues.Add(ValidationIssue.Info(IssueCodes.WidgetMigrated, "Widget \"b\" isn't needed any more and was removed.", "None needed."));
        var dialogs = RenderHosts();
        var cut = RenderPage();
        OpenMenu(cut);
        ClickMenuItem("Import");
        dialogs.WaitForAssertion(() => Assert.NotNull(dialogs.Find("#import-file")));
        dialogs.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("{ }", "hello.flowchemy.json"));
        dialogs.WaitForAssertion(() => Assert.NotNull(dialogs.Find("#import-name")));

        dialogs.On("#import", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal(["Imported as \"Imported\".", "2 widgets were upgraded to their new versions."], SnackbarMessages));
    }

    [Fact]
    public void Import_FileWithErrors_OffersNoImportAnyway()
    {
        Api.ImportIssues.Add(ValidationIssue.Error(IssueCodes.UnknownWidgetType, "Unknown widget type \"flowchemy.promt-template\".", "Did you mean flowchemy.prompt-template?"));
        var dialogs = RenderHosts();
        var cut = RenderPage();
        OpenMenu(cut);
        ClickMenuItem("Import");
        dialogs.WaitForAssertion(() => Assert.NotNull(dialogs.Find("#import-file")));
        dialogs.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("{ }", "hello.flowchemy.json"));
        dialogs.WaitForAssertion(() => Assert.NotNull(dialogs.Find("#import-name")));

        dialogs.On("#import", each => each.Click());

        dialogs.WaitForAssertion(() => Assert.StartsWith("The file has errors", dialogs.Find("#report-title").TextContent.Trim(), StringComparison.Ordinal));
        Assert.Empty(dialogs.FindAll("#import-anyway"));
        Assert.Contains("Did you mean flowchemy.prompt-template?", dialogs.Find("#report").TextContent, StringComparison.Ordinal);
        dialogs.On("#import-cancel", each => each.Click());
        dialogs.WaitForAssertion(() => Assert.Empty(dialogs.FindAll("#import-file")));
        Assert.Empty(Navigation.History);
    }

    [Fact]
    public void Import_FileOverFiveMegabytes_IsRefusedBeforeSending()
    {
        var dialogs = RenderHosts();
        var cut = RenderPage();
        OpenMenu(cut);
        ClickMenuItem("Import");
        dialogs.WaitForAssertion(() => Assert.NotNull(dialogs.Find("#import-file")));

        dialogs.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromBinary(new byte[ImportDialog.MaxFileBytes + 1], "big.flowchemy.json"));

        dialogs.WaitForAssertion(() => Assert.Equal("The file is larger than 5 MB.", dialogs.Find("#error").TextContent.Trim()));
        Assert.True(dialogs.Find("#import").HasAttribute("disabled"));
        Assert.Empty(Api.Imports);
    }

    [Fact]
    public void Export_Allowed_AsksTheServerFirstThenDownloadsTheFile()
    {
        RenderHosts();
        var cut = RenderPage();
        OpenMenu(cut);

        Popovers.On("#export-menu", each => each.Click());

        cut.WaitForAssertion(() => Assert.EndsWith($"api/v1/projects/{_project.Id}/export", Navigation.Uri, StringComparison.Ordinal));
        Assert.Contains($"CheckExport {_project.Id}", Api.Calls);
        Assert.Empty(SnackbarMessages);
    }

    [Fact]
    public void Export_Refused_SaysWhyOnThePageAndDownloadsNothing()
    {
        // M14's follow-up: a refused export used to open the server's JSON answer in place of the editor.
        RenderHosts();
        var cut = RenderPage();
        var before = Navigation.Uri;
        Api.FailWith(nameof(IEditorApi.CheckExportAsync), new ApiException("The export holds what looks like a secret. Move it to an API key.", 422));
        OpenMenu(cut);

        Popovers.On("#export-menu", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal(["The export holds what looks like a secret. Move it to an API key."], SnackbarMessages));
        Assert.Equal(before, Navigation.Uri);
    }

    [Fact]
    public void Export_TooManyRequests_SaysSoAndDownloadsNothing()
    {
        RenderHosts();
        var cut = RenderPage();
        var before = Navigation.Uri;
        Api.FailWith(nameof(IEditorApi.CheckExportAsync), new ApiException("Too many requests. Wait a minute and try again.", 429));
        OpenMenu(cut);

        Popovers.On("#export-menu", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal(["Too many requests. Wait a minute and try again."], SnackbarMessages));
        Assert.Equal(before, Navigation.Uri);
    }

    [Fact]
    public void Export_WithUnsavedChanges_SaysTheFileHasTheSavedVersion()
    {
        RenderHosts();
        var cut = RenderPage();
        cut.On("#add-widget", each => each.Click());
        cut.On("[data-widget='flowchemy.text-input']", each => each.Click());
        OpenMenu(cut);

        Popovers.On("#export-menu", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal(["The export has the last saved version. Save first to include your latest changes."], SnackbarMessages));
    }

    [Fact]
    public void Duplicate_MenuItem_OpensTheCopy()
    {
        RenderHosts();
        var cut = RenderPage();
        OpenMenu(cut);

        ClickMenuItem("Duplicate");

        cut.WaitForAssertion(() => Assert.EndsWith($"/projects/{Api.Projects[^1].Id}", Navigation.Uri, StringComparison.Ordinal));
        Assert.Equal("Hello World (copy)", Api.Projects[^1].Name);
        Assert.Contains($"DuplicateProject {_project.Id}", Api.Calls);
    }

    [Fact]
    public void Run_AnotherProjectOpened_LeavesTheLastRunBehind()
    {
        var other = Api.AddProject("Other");
        Api.Workflows[other.Id] = (1, EditorModelTests.HelloWorld());
        var cut = RenderPage();
        cut.On("#run", each => each.Click());
        cut.On("#run-start", each => each.Click());
        cut.WaitForAssertion(() => Assert.Contains("Finished", cut.Find("#run-status").TextContent, StringComparison.Ordinal));

        cut.Render(parameters => parameters.Add(page => page.Id, other.Id));

        cut.WaitForAssertion(() => Assert.StartsWith("Press Run", cut.Find("#run-status").TextContent, StringComparison.Ordinal));
        Assert.Empty(cut.FindAll("#console button"));
    }

    [Fact]
    public void Run_ChartPublished_ShowsItsSvgAsAnImage()
    {
        var spec = new ChartSpec(ChartKind.Bar, "Remaining by client", "client", "Remaining", ["Acme"], [new ChartSeries("Remaining", [299.5m])]);
        var svg = "<svg xmlns=\"http://www.w3.org/2000/svg\"><text>&lt;script&gt;</text></svg>";
        Api.RunEvents.Insert(Api.RunEvents.Count - 1, new ResultPublished("llm", "Remaining by client", "chart", JsonSerializer.SerializeToElement(new Chart(spec, svg), JsonSerializerOptions.Web)));
        var cut = RenderPage();
        cut.On("#run", each => each.Click());

        cut.On("#run-start", each => each.Click());

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("img.result-chart")));
        var image = cut.Find("img.result-chart");
        Assert.Equal("data:image/svg+xml;base64," + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(svg)), image.GetAttribute("src"));
        Assert.Equal("Remaining by client", image.GetAttribute("alt"));
        Assert.Empty(cut.FindAll("#run-results svg text")); // never inline; the icons are the only SVG
    }

    [Theory]
    [InlineData(null, "—")]
    [InlineData(999L, "999 ms")]
    [InlineData(1500L, "1.5 s")]
    [InlineData(2000L, "2.0 s")]
    public void Seconds_Milliseconds_ReadsAsTime(long? milliseconds, string expected)
    {
        Assert.Equal(expected, StepInspector.Seconds(milliseconds));
    }

    [Theory]
    [InlineData(3, 7, "workflows[0].name", "FCH2001 · error · line 3, col 7 · workflows[0].name")]
    [InlineData(3, null, "", "FCH2001 · error · line 3")]
    [InlineData(null, null, null, "FCH2001 · error")]
    public void Heading_Issue_NamesCodeSeverityPositionAndPath(int? line, int? column, string? path, string expected)
    {
        var issue = ValidationIssue.Error("FCH2001", "Missing.") with { Line = line, Column = column, Path = path };

        Assert.Equal(expected, ImportDialog.Heading(issue));
    }

    [Fact]
    public async Task ImportDialog_NullArguments_Throw()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() => ImportDialog.ShowAsync(null!));
        Assert.Throws<ArgumentNullException>(() => ImportDialog.Heading(null!));
    }

    private static AngleSharp.Dom.IElement StepTab(IRenderedComponent<ProjectPage> cut) =>
        cut.FindAll(".mud-tab").Single(tab => tab.TextContent.Trim() == "Step");

    private static void OpenMenu(IRenderedComponent<ProjectPage> cut) => cut.On("button[aria-label='Project settings']", each => each.Click());

    [Fact]
    public void BreakpointToggle_OnACard_SetsItAndOffersStopAtBreakpoints()
    {
        var cut = RenderPage();
        cut.On("#run", each => each.Click());
        Assert.Empty(cut.FindAll("#stop-at-breakpoints"));

        cut.On("[data-node=llm] .breakpoint", each => each.Click());

        Assert.Equal("true", cut.Find("[data-node=llm] .breakpoint").GetAttribute("aria-pressed"));
        Assert.NotNull(cut.Find("#stop-at-breakpoints"));
    }

    [Fact]
    public void Run_OverACap_SaysItWaitsForAPlaceAndCancelStopsItBeforeItStarts()
    {
        // R8.17: the run's stream says the run's id and what it waits for before its first event, so the panel can
        // say so and Cancel reaches a run that hasn't started.
        var hold = new TaskCompletionSource();
        Api.RunHold = hold.Task;
        Api.RunEvents.Clear();
        Api.RunAccepted = new RunWaits.Accepted("run-3", RunWaits.User);
        var cut = RenderPage();
        cut.On("#run", each => each.Click());

        cut.On("#run-start", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal(
            "Waiting for a place. You have as many runs going as one person may. It starts when one of them ends.", cut.Find("#run-status").TextContent));
        Assert.Equal("Waiting for a place.", cut.Find("#pause-state").TextContent);
        Assert.True(cut.Find("#pause-run").HasAttribute("disabled"));
        cut.On("#run-cancel", each => each.Click());
        cut.WaitForAssertion(() => Assert.Equal("The run was cancelled.", cut.Find("#run-status").TextContent));
        Assert.Equal([("run-3", RunCommand.Stop)], Api.RunCommands);
    }

    [Fact]
    public void Run_ThatRuns_PauseSendsThePauseCommandAndSaysWhenItIsNotTaken()
    {
        // R8.16: pause is a command on the run, sent by its id; a run that moved on, or has no place to wait, says so.
        var hold = new TaskCompletionSource();
        Api.RunHold = hold.Task;
        Api.RunEvents.Clear();
        Api.RunEvents.AddRange([new RunStarted("run-9", "main"), new WidgetStarted("llm")]);
        Api.RunAccepted = new RunWaits.Accepted("run-9", null);
        var cut = RenderPage();
        var snackbars = Render<MudBlazor.MudSnackbarProvider>();
        cut.On("#run", each => each.Click());
        cut.On("#run-start", each => each.Click());
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#pause-run:not([disabled])")));

        cut.On("#pause-run", each => each.Click());
        Api.RefusedCommands.Add(RunCommand.Pause);
        cut.On("#pause-run", each => each.Click());

        Assert.Equal([("run-9", RunCommand.Pause), ("run-9", RunCommand.Pause)], Api.RunCommands);
        snackbars.WaitForAssertion(() => Assert.Contains("The run can't be paused now", snackbars.Markup, StringComparison.Ordinal));
        hold.SetResult();
    }

    [Fact]
    public void Run_PausedAtABreakpoint_ShowsTheTerminalToolbarAndSendsItsCommands()
    {
        var hold = new TaskCompletionSource();
        Api.RunHold = hold.Task;
        Api.RunEvents.Clear();
        Api.RunEvents.AddRange([new RunStarted("run-9", "main"), new RunPaused("llm", "before")]);
        var cut = RenderPage();
        cut.On("[data-node=llm] .breakpoint", each => each.Click());
        cut.On("#run", each => each.Click());

        cut.On("#run-start", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal("Paused before LLM Chat.", cut.Find("#pause-state").TextContent));
        Assert.True(Assert.Single(Api.RunRequests).StopAtBreakpoints);
        Assert.Contains("run-paused", cut.Find("[data-node=llm]").ClassName, StringComparison.Ordinal);
        cut.On("#pause-step", each => each.Click());
        cut.On("#pause-step-into", each => each.Click());
        cut.On("#pause-continue", each => each.Click());
        cut.On("#pause-stop", each => each.Click());
        Assert.Equal(
            [("run-9", RunCommand.Step), ("run-9", RunCommand.StepInto), ("run-9", RunCommand.Continue), ("run-9", RunCommand.Stop)],
            Api.RunCommands);
        hold.SetResult();
    }

    [Fact]
    public void Run_PausedWidgetEdited_ContinuesWithTheEditsAndSaysSo()
    {
        // DEC-091: an edit to the paused widget turns Continue into Continue with my edits.
        var hold = new TaskCompletionSource();
        Api.RunHold = hold.Task;
        Api.RunEvents.Clear();
        Api.RunEvents.AddRange([new RunStarted("run-9", "main"), new RunPaused("llm", "before")]);
        var cut = RenderPage();
        cut.On("[data-node=llm] .breakpoint", each => each.Click());
        cut.On("#run", each => each.Click());
        cut.On("#run-start", each => each.Click());
        cut.WaitForAssertion(() => Assert.Equal("Paused before LLM Chat.", cut.Find("#pause-state").TextContent));
        var session = cut.FindComponent<StepInspector>().Instance.Session;

        cut.On(_ => session.Model.SetProperty("llm", "model", "llama3.2"));
        cut.WaitForAssertion(() => Assert.Equal("Continue with my edits", cut.Find("#pause-continue").TextContent.Trim()));
        cut.On("#pause-continue", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal("run-9", Assert.Single(Api.ContinuedEdits).RunId));
        Assert.Equal("llama3.2", Api.ContinuedEdits[0].Properties["model"]!.GetValue<string>());
        Assert.Empty(Api.RunCommands);
        Assert.Contains("✎ Continued with your edits to LLM Chat (Model).", cut.Find("#console").TextContent, StringComparison.Ordinal);
        hold.SetResult();
    }

    [Fact]
    public void Run_PausedWidgetEditsRefused_StaysPausedAndSaysWhy()
    {
        var hold = new TaskCompletionSource();
        Api.RunHold = hold.Task;
        Api.ContinueEditsAnswer = ["\"Model\" must be text."];
        Api.RunEvents.Clear();
        Api.RunEvents.AddRange([new RunStarted("run-9", "main"), new RunPaused("llm", "before")]);
        var cut = RenderPage();
        cut.On("[data-node=llm] .breakpoint", each => each.Click());
        cut.On("#run", each => each.Click());
        cut.On("#run-start", each => each.Click());
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#pause-continue:not([disabled])")));
        var session = cut.FindComponent<StepInspector>().Instance.Session;

        cut.On(_ => session.Model.SetProperty("llm", "model", "llama3.2"));
        cut.On("#pause-continue", each => each.Click());

        cut.WaitForAssertion(() => Assert.Single(Api.ContinuedEdits));
        Assert.DoesNotContain("Continued with your edits", cut.Find("#console").TextContent, StringComparison.Ordinal);
        Assert.Equal("Continue with my edits", cut.Find("#pause-continue").TextContent.Trim());
        hold.SetResult();
    }

    [Fact]
    public void Pins_OnAWidget_MarkTheCardAndRunsUseThemUntilSwitchedOff()
    {
        // DEC-091: a pinned widget shows 📌, and runs take its pins while Use pins is on.
        Api.Pins.Add((_project.Id, "main", new PinDto("llm", "response", "text", "Pinned hello")));
        var cut = RenderPage();
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-node=llm] .pin-mark")));
        Assert.Empty(cut.FindAll("[data-node=tone] .pin-mark"));
        cut.On("#run", each => each.Click());

        cut.On("#run-start", each => each.Click());
        cut.WaitForAssertion(() => Assert.True(Assert.Single(Api.RunRequests).UsePins));
        // MudSwitch may put the id on its input or on a wrapper around it.
        cut.On("#use-pins", usePins => (usePins.TagName == "INPUT" ? usePins : usePins.QuerySelector("input")!).Change(false));
        cut.On("#run-start", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal(2, Api.RunRequests.Count));
        Assert.False(Api.RunRequests[1].UsePins);
    }

    [Fact]
    public void Run_WithoutPins_DoesNotAskForThem()
    {
        var cut = RenderPage();
        cut.On("#run", each => each.Click());

        cut.On("#run-start", each => each.Click());

        cut.WaitForAssertion(() => Assert.False(Assert.Single(Api.RunRequests).UsePins));
        Assert.Empty(cut.FindAll("#use-pins"));
    }

    [Fact]
    public void PinPanel_SampleTextPinned_IsKeptAndShown()
    {
        var cut = RenderPage();
        cut.On("#run", each => each.Click());
        cut.On("[data-node=llm]", each => each.Click());
        cut.On(screen => StepTab(screen).Click());

        cut.On("[data-port=response] .pin-edit", each => each.Click());
        cut.On(".pin-draft textarea", each => each.Change("A sample reply"));
        cut.On(".pin-save", each => each.Click());

        cut.WaitForAssertion(() => Assert.Contains("📌 A sample reply", cut.Find("[data-port=response] .pin-preview").TextContent, StringComparison.Ordinal));
        Assert.Equal(("llm", "response", "text"), (Api.Pins[0].Pin.WidgetId, Api.Pins[0].Pin.PortId, Api.Pins[0].Pin.DataType));
        Assert.NotNull(cut.Find("[data-node=llm] .pin-mark"));

        cut.On("[data-port=response] .pin-remove", each => each.Click());
        cut.WaitForAssertion(() => Assert.Empty(Api.Pins));
        Assert.Empty(cut.FindAll("[data-node=llm] .pin-mark"));
    }

    [Fact]
    public void Run_StopAtBreakpointsSwitchedOff_DoesNotAskToPause()
    {
        var cut = RenderPage();
        cut.On("[data-node=llm] .breakpoint", each => each.Click());
        cut.On("#run", each => each.Click());
        cut.On("input#stop-at-breakpoints", each => each.Change(false));

        cut.On("#run-start", each => each.Click());

        cut.WaitForAssertion(() => Assert.False(Assert.Single(Api.RunRequests).StopAtBreakpoints));
    }

    private IRenderedComponent<ProjectPage> RenderPage() =>
        Render<ProjectPage>(parameters => parameters.Add(page => page.Id, _project.Id));
}
