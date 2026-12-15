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
                Type = "flowchemy.prompt-template",
                Version = 1,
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
