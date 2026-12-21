using System.Text.Json.Nodes;
using NeuRail.Core.Catalog;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Validation;
using NeuRail.Engine.Tests.SampleWidgets;
using static NeuRail.Engine.Tests.Workflows;

namespace NeuRail.Engine.Tests;

/// <summary><i>Continue with my edits</i> (DEC-091): new properties for the widget a run is paused before.</summary>
public sealed class EditAndContinueTests
{
    private static readonly WidgetCatalog Catalog = new([typeof(SourceWidget), typeof(UpperWidget), typeof(SinkWidget), typeof(TracingWidget)]);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // a → u → s, paused before a.
    private static WorkflowDocument Line() => Workflow(
        [Node("a", "test.source", new JsonObject { ["value"] = "hi" }) with { Breakpoints = ["before"] }, Node("u", "test.upper"), Node("s", "test.sink")],
        ("a.text", "u.text"),
        ("u.upper", "s.text"));

    private static async Task<List<RunEvent>> DriveAsync(EngineHarness harness, WorkflowDocument workflow, RunControl control, Action<RunPaused> answer)
    {
        var events = new List<RunEvent>();
        await foreach (var runEvent in harness.Runner.RunAsync(workflow, EngineHarness.WorkspaceId, RunOptions.Default with { Control = control }, Token))
        {
            events.Add(runEvent);
            if (runEvent is RunPaused paused)
            {
                answer(paused);
            }
        }

        return events;
    }

    [Fact]
    public async Task Continue_WithEditsBeforeAWidget_RunsItAndWhatFollowsWithThem()
    {
        var harness = new EngineHarness(catalog: Catalog);
        using var control = new RunControl(harness.Time, TimeSpan.FromMinutes(15));

        var events = await DriveAsync(harness, Line(), control, paused => Assert.True(control.Continue(new JsonObject { ["value"] = "bye" }, out _)));

        Assert.Equal(["a:bye", "u:BYE"], events.OfType<WidgetSucceeded>().Where(step => step.Outputs.Count > 0).Select(step => $"{step.WidgetId}:{step.Outputs[0].Text}"));
        Assert.Equal(ResumeKind.Continue, Assert.Single(events.OfType<RunResumed>()).How);
    }

    [Fact]
    public async Task Continue_WithEditsThatFailTheChecks_RefusesThemAndStaysPaused()
    {
        var harness = new EngineHarness(catalog: Catalog);
        using var control = new RunControl(harness.Time, TimeSpan.FromMinutes(15));
        IReadOnlyList<ValidationIssue> errors = [];
        var refused = true;

        var events = await DriveAsync(harness, Line(), control, _ =>
        {
            refused = !control.Continue(new JsonObject { ["value"] = 42 }, out errors);
            Assert.NotNull(control.Paused);
            Assert.True(control.Continue());
        });

        Assert.True(refused);
        Assert.Equal(("value", IssueCodes.InvalidPropertyValue), (Assert.Single(errors).Path, errors[0].Code));
        Assert.Equal("hi", events.OfType<WidgetSucceeded>().First(step => step.WidgetId == "a").Outputs[0].Text);
    }

    [Fact]
    public async Task Continue_WithEditsAtACheckpoint_IsRefusedWithoutErrors()
    {
        var harness = new EngineHarness(catalog: Catalog);
        using var control = new RunControl(harness.Time, TimeSpan.FromMinutes(15));
        var workflow = Workflow([Node("t", "test.tracing") with { Breakpoints = ["before-call"] }, Node("s", "test.sink")], ("t.text", "s.text"));
        var taken = true;
        IReadOnlyList<ValidationIssue> errors = [new ValidationIssue("x", IssueSeverity.Error, "x")];

        await DriveAsync(harness, workflow, control, _ =>
        {
            taken = control.Continue([], out errors);
            Assert.True(control.Continue());
        });

        Assert.False(taken);
        Assert.Empty(errors);
    }

    [Fact]
    public void Continue_WithEditsWhileNotPaused_ReturnsFalse()
    {
        using var control = new RunControl(TimeProvider.System, TimeSpan.FromMinutes(1));

        Assert.False(control.Continue([], out var errors));
        Assert.Empty(errors);
    }

    [Fact]
    public async Task Continue_WithEditsThatRemoveAProperty_RunsWithItsDefault()
    {
        var harness = new EngineHarness(catalog: Catalog);
        using var control = new RunControl(harness.Time, TimeSpan.FromMinutes(15));

        // The edit drops Value: the widget runs as a fresh one would, with Value's default ("Hi"), not the old "hi".
        var events = await DriveAsync(harness, Line(), control, paused => Assert.True(control.Continue([], out _)));

        Assert.Equal("Hi", events.OfType<WidgetSucceeded>().First(step => step.WidgetId == "a").Outputs[0].Text);
    }
}
