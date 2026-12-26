using System.Text.Json.Nodes;
using NeuRail.Core.Model;
using NeuRail.Core.Serialization;
using NeuRail.Core.Validation;

namespace NeuRail.Core.Tests.Serialization;

/// <summary>The workflow-level writer and reader that storage uses (DEC-006): same form and checks as in a project.</summary>
public sealed class WorkflowSerializerTests
{
    private static readonly WorkflowDocument NamedInputs = new()
    {
        Id = "main",
        Name = "Main",
        Widgets =
        [
            new WidgetNode { Id = "greeting", Type = "flowchemy.text-input", Version = 1, Position = new Position(0, 0), Properties = new JsonObject { ["value"] = "Héllo \"there\"" } },
            new WidgetNode
            {
                Id = "template",
                Type = "flowchemy.brief",
                Version = 2,
                Position = new Position(300, 0),
                Inputs = new Dictionary<string, InputSettings> { ["input"] = new() { Names = ["greeting"], Combine = InputCombine.Zip } },
            },
        ],
        Links = [new Link("greeting.text", "template.input") { Name = "greeting" }],
    };

    [Fact]
    public void Write_NamedInputs_WritesTheCanonicalLayout()
    {
        var text = WorkflowSerializer.Write(NamedInputs);

        Assert.DoesNotContain('\r', text);
        Assert.EndsWith("}\n", text, StringComparison.Ordinal);
        Assert.Contains("\"value\": \"Héllo \\\"there\\\"\"", text, StringComparison.Ordinal);
        Assert.Contains("""
                  "inputs": {
                    "input": {
                      "names": [
                        "greeting"
                      ],
                      "combine": "zip"
                    }
                  }
            """.ReplaceLineEndings("\n"), text, StringComparison.Ordinal);
        Assert.Contains("""
                {
                  "from": "greeting.text",
                  "to": "template.input",
                  "name": "greeting"
                }
            """.ReplaceLineEndings("\n"), text, StringComparison.Ordinal);
        Assert.DoesNotContain("ifSourceFails", text, StringComparison.Ordinal);
        Assert.DoesNotContain("null", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Read_WhatWriteWrote_RoundTripsByteForByte()
    {
        var text = WorkflowSerializer.Write(NamedInputs);

        var result = WorkflowSerializer.Read(text);

        Assert.True(result.Succeeded);
        Assert.Empty(result.Issues);
        Assert.Equal(text, WorkflowSerializer.Write(result.Workflow!));
    }

    [Fact]
    public void Read_FramesAndFlowWidgets_RoundTripByteForByte()
    {
        var workflow = new WorkflowDocument
        {
            Id = "main",
            Name = "Main",
            Widgets =
            [
                new WidgetNode { Id = "start", Type = "flowchemy.start", Version = 1, Position = new Position(0, 0), Properties = new JsonObject { ["inputs"] = new JsonObject { ["margin"] = "number, required = 0.10" } } },
                new WidgetNode { Id = "each", Type = "flowchemy.for-each", Version = 1, Position = new Position(200, 0), Properties = new JsonObject { ["continueOnFailure"] = true } },
                new WidgetNode { Id = "sum", Type = "flowchemy.llm-chat", Version = 1, Position = new Position(420, 40) },
                new WidgetNode { Id = "if", Type = "flowchemy.if-else", Version = 1, Position = new Position(700, 0), Properties = new JsonObject { ["condition"] = "$var:margin < 0.10" } },
                new WidgetNode { Id = "end", Type = "flowchemy.brief", Version = 2, Position = new Position(900, 0), Properties = new JsonObject { ["brief"] = "{input}" }, Result = new ResultSettings { Show = true, Name = "Review", Outputs = new Dictionary<string, string> { ["prompt"] = "Mine" } }, Collapsed = true },
            ],
            Links = [new Link("each.item", "sum.prompt"), new Link("sum.response", "each.result"), new Link("if.yes", "end.input")],
            Frames = [new Frame { Id = "frame-1", Owner = "each", Position = new Position(380, 0), Size = new CanvasSize(260.5, 180), Widgets = ["sum"] }],
        };
        var text = WorkflowSerializer.Write(workflow);

        var read = WorkflowSerializer.Read(text);

        Assert.Empty(read.Issues);
        Assert.Equal(text, WorkflowSerializer.Write(read.Workflow!));
        var frame = Assert.Single(read.Workflow!.Frames!);
        Assert.Equal(("frame-1", "each", new CanvasSize(260.5, 180), "sum"), (frame.Id, frame.Owner, frame.Size, Assert.Single(frame.Widgets)));
        Assert.Contains("\"frames\": [", text, StringComparison.Ordinal);
        var result = read.Workflow.Widgets[4].Result!;
        Assert.Equal((true, "Review", "Mine"), (result.Show, result.Name, result.Outputs!["prompt"]));
    }

    [Fact]
    public void Write_WithoutFrames_LeavesTheFieldOut()
    {
        Assert.DoesNotContain("frames", WorkflowSerializer.Write(NamedInputs), StringComparison.Ordinal);
    }

    [Fact]
    public void Write_SameAsTheWorkflowInsideAProjectFile()
    {
        var project = ProjectSerializer.Write(new ProjectDocument { Name = "P", Workflows = [NamedInputs] });

        var workflow = WorkflowSerializer.Write(NamedInputs);

        var indented = string.Join('\n', workflow.TrimEnd('\n').Split('\n').Select(line => "    " + line));
        Assert.Contains(indented, project, StringComparison.Ordinal);
    }

    [Fact]
    public void Read_ErrorsHavePathsFromTheWorkflow()
    {
        var result = WorkflowSerializer.Read("""{ "id": "main", "name": "Main", "widgets": [ { "id": "Bad Id" } ], "links": [] }""");

        Assert.False(result.Succeeded);
        Assert.Contains(result.Issues, issue => issue.Code == IssueCodes.InvalidId && issue.Path == "widgets[0].id");
        Assert.Contains(result.Issues, issue => issue.Code == IssueCodes.RequiredFieldMissing && issue.Path == "widgets[0].type");
    }

    [Fact]
    public void Read_NotAnObject_ReportsTheWorkflow()
    {
        var result = WorkflowSerializer.Read("[]");

        var issue = Assert.Single(result.Issues);
        Assert.Equal((IssueCodes.InvalidFieldValue, "the workflow"), (issue.Code, issue.Path));
    }

    [Fact]
    public void Read_InvalidJson_ReportsLineAndColumn()
    {
        var result = WorkflowSerializer.Read("{\n  \"id\": \"main\",\n  \"name\" \"Main\"\n}");

        var issue = Assert.Single(result.Issues);
        Assert.Equal((IssueCodes.InvalidJson, 3), (issue.Code, issue.Line));
    }

    [Fact]
    public void Read_LargerThanTheLimit_ReportsFch1004()
    {
        var result = WorkflowSerializer.Read(WorkflowSerializer.Write(NamedInputs), new ProjectReadOptions { MaxBytes = 100 });

        Assert.Equal(IssueCodes.TooLargeOrTooDeep, Assert.Single(result.Issues).Code);
    }

    [Fact]
    public void Read_MoreWidgetsThanTheLimit_ReportsFch1004()
    {
        var result = WorkflowSerializer.Read(WorkflowSerializer.Write(NamedInputs), new ProjectReadOptions { MaxWidgetsPerWorkflow = 1 });

        var issue = Assert.Single(result.Issues);
        Assert.Equal((IssueCodes.TooLargeOrTooDeep, "widgets"), (issue.Code, issue.Path));
    }

    [Fact]
    public void Read_UnknownField_WarnsAndSucceeds()
    {
        var result = WorkflowSerializer.Read("""{ "id": "main", "name": "Main", "widgets": [], "links": [], "notes": "x" }""");

        Assert.True(result.Succeeded);
        Assert.Equal(("notes", IssueSeverity.Warning), (Assert.Single(result.Issues).Path, result.Issues[0].Severity));
    }

    [Fact]
    public void WriteAndRead_Null_Throw()
    {
        Assert.Throws<ArgumentNullException>(() => WorkflowSerializer.Write(null!));
        Assert.Throws<ArgumentNullException>(() => WorkflowSerializer.Read(null!));
    }
}
