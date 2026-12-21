using System.Text.Json;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Serialization;
using NeuRail.Core.Widgets;

namespace NeuRail.Core.Tests.Widgets;

/// <summary>Trace entries, breakpoints and the trace run event (DEC-070).</summary>
public sealed class TraceEntryTests
{
    [Fact]
    public void Create_CutsToTheLimits()
    {
        var details = Enumerable.Range(0, TraceEntry.MaxDetails + 5).ToDictionary(i => $"k{i}", i => i == 0 ? new string('x', TraceEntry.MaxDetailLength + 10) : "v");

        var entry = TraceEntry.Create(TraceKind.Info, new string('m', TraceEntry.MaxMessageLength + 1), details);

        Assert.Equal(TraceEntry.MaxMessageLength, entry.Message.Length);
        Assert.EndsWith("…", entry.Message, StringComparison.Ordinal);
        Assert.Equal(TraceEntry.MaxDetails, entry.Details!.Count);
        Assert.Equal(TraceEntry.MaxDetailLength, entry.Details["k0"].Length);
    }

    [Fact]
    public void Create_NoDetails_Null()
    {
        Assert.Null(TraceEntry.Create(TraceKind.Step, "x", new Dictionary<string, string>()).Details);
        Assert.Throws<ArgumentNullException>(() => TraceEntry.Create(TraceKind.Step, null!));
    }

    [Fact]
    public void TraceRaised_RoundTripsAsJson()
    {
        RunEvent raised = new TraceRaised("w1", TraceEntry.Create(TraceKind.Query, "Reading Customer.", new Dictionary<string, string> { ["query"] = "SELECT id FROM customers" }));

        var json = JsonSerializer.Serialize(raised, JsonSerializerOptions.Web);
        var back = (TraceRaised)JsonSerializer.Deserialize<RunEvent>(json, JsonSerializerOptions.Web)!;

        Assert.Contains("\"type\":\"traceRaised\"", json, StringComparison.Ordinal);
        Assert.Contains("\"kind\":\"query\"", json, StringComparison.Ordinal);
        Assert.Equal("w1", back.WidgetId);
        Assert.Equal("SELECT id FROM customers", back.Entry.Details!["query"]);
    }

    [Fact]
    public void Breakpoints_RoundTripInTheWorkflowJson()
    {
        var workflow = new WorkflowDocument
        {
            Id = "main",
            Name = "Main",
            Widgets = [new WidgetNode { Id = "chat", Type = "flowchemy.chat", Version = 1, Position = new Position(0, 0), Breakpoints = [WidgetBase.BreakpointBefore, "before-query"] }],
        };

        var json = WorkflowSerializer.Write(workflow);
        var back = WorkflowSerializer.Read(json);

        Assert.Contains("\"breakpoints\"", json, StringComparison.Ordinal);
        Assert.Empty(back.Issues);
        Assert.Equal(["before", "before-query"], back.Workflow!.Widgets[0].Breakpoints);
        Assert.Equal(json, WorkflowSerializer.Write(back.Workflow));
    }

    [Fact]
    public void Breakpoints_None_NotWritten() =>
        Assert.DoesNotContain(
            "breakpoints",
            WorkflowSerializer.Write(new WorkflowDocument { Id = "main", Name = "Main", Widgets = [new WidgetNode { Id = "a", Type = "t", Version = 1, Position = new Position(0, 0) }] }),
            StringComparison.Ordinal);
}
