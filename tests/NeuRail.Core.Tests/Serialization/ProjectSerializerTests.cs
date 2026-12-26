using NeuRail.Core.Model;
using NeuRail.Core.Serialization;
using NeuRail.Core.Variables;
using NeuRail.Core.Validation;
using NeuRail.TestKit;

namespace NeuRail.Core.Tests.Serialization;

public sealed class ProjectSerializerTests
{
    [Theory]
    [InlineData(Fixtures.HelloWorld)]
    [InlineData(Fixtures.DocumentSummary)]
    public void Read_CanonicalFixture_RoundTripsByteForByte(string fixture)
    {
        var json = Fixtures.Read(fixture);

        var result = ProjectSerializer.Read(json);

        Assert.True(result.Succeeded, Describe(result));
        Assert.Empty(result.Issues);
        Assert.Equal(json, ProjectSerializer.Write(result.Project!));
    }

    /// <summary>The <c>$schema</c> URL exports wrote before the repository was renamed (DEC-062).</summary>
    private const string FlowchemySchemaUrl = "https://raw.githubusercontent.com/mksonline/Flowchemy/main/docs/schema/flowchemy-project.schema.json";

    [Fact]
    public void SchemaUrl_AfterTheRepositoryRename_PointsToTheNeuRailRepository()
    {
        Assert.StartsWith("https://raw.githubusercontent.com/mksonline/NeuRail/main/", ProjectDocument.SchemaUrl, StringComparison.Ordinal);
        Assert.EndsWith("/docs/schema/flowchemy-project.schema.json", ProjectDocument.SchemaUrl, StringComparison.Ordinal);
    }

    [Fact]
    public void Read_HelloWorld_MapsEveryField()
    {
        var project = ProjectSerializer.Read(Fixtures.Read(Fixtures.HelloWorld)).Project!;

        // A genuine Flowchemy export: it keeps the $schema URL of the old repository name (DEC-062).
        Assert.Equal(FlowchemySchemaUrl, project.Schema);
        Assert.Equal(ProjectDocument.FormatName, project.Format);
        Assert.Equal(ProjectDocument.CurrentFormatVersion, project.FormatVersion);
        Assert.Equal("Hello World", project.Name);
        Assert.Equal("My first Flowchemy workflow", project.Description);
        Assert.Equal("2026-11-15T22:00:00Z", project.ExportedAt);
        Assert.Equal("Flowchemy 0.1.0", project.ExportedBy);

        var workflow = Assert.Single(project.Workflows);
        string[] widgetIds = ["name", "greeting", "llm", "llm-agent"];
        Assert.Equal(WorkflowDocument.MainId, workflow.Id);
        Assert.Equal(widgetIds, workflow.Widgets.Select(widget => widget.Id));
        Assert.Equal("Name", workflow.Widgets[0].Label);
        Assert.Equal([new Link("greeting.prompt", "llm.brief"), new Link("llm-agent.out", "llm.agent")], workflow.Links.Skip(1));
        Assert.Equal(new Viewport(0, 0, 1), workflow.Viewport);

        // The Hub (DEC-173) holds no setting of its own: an Agent card names its agent, and its Answer is the result.
        var llm = workflow.Widgets[2];
        Assert.Equal("flowchemy.hub", llm.Type);
        Assert.Equal(1, llm.Version);
        Assert.Null(llm.Label);
        Assert.Equal(new Position(680, 120), llm.Position);
        Assert.Empty(llm.Properties!);
        Assert.Equal("Greeting", llm.Result!.Outputs!["answer"]);
        Assert.Equal(("flowchemy.agent", "LLM Chat"), (workflow.Widgets[3].Type, workflow.Widgets[3].Properties!["agent"]!.GetValue<string>()));

        // The agent the widget names is the project's (DEC-172): its assistant, model and creativity.
        Assert.Equal(new AgentDefinition { Name = "LLM Chat", Assistant = "Local Ollama", Model = "llama3.2", Temperature = 0.7 }, Assert.Single(project.Configuration!.Agents!));
    }

    [Fact]
    public void Write_NewProject_WritesCanonicalLayout()
    {
        var project = new ProjectDocument
        {
            Name = "Tiny",
            Workflows = [new WorkflowDocument { Id = WorkflowDocument.MainId, Name = "Main" }],
        };

        var json = ProjectSerializer.Write(project);

        var expected = """
            {
              "format": "flowchemy.project",
              "formatVersion": 1,
              "name": "Tiny",
              "workflows": [
                {
                  "id": "main",
                  "name": "Main",
                  "widgets": [],
                  "links": []
                }
              ]
            }

            """.ReplaceLineEndings("\n");
        Assert.Equal(expected, json);
    }

    [Fact]
    public void Write_ProjectWithCategory_WritesItAfterTheDescriptionAndReadsItBack()
    {
        var project = new ProjectDocument
        {
            Name = "Tiny",
            Description = "Small",
            Category = "Demos",
            Workflows = [new WorkflowDocument { Id = WorkflowDocument.MainId, Name = "Main" }],
        };

        var json = ProjectSerializer.Write(project);
        var result = ProjectSerializer.Read(json);

        Assert.Contains("\"description\": \"Small\",\n  \"category\": \"Demos\",", json, StringComparison.Ordinal);
        Assert.True(result.Succeeded, Describe(result));
        Assert.Equal("Demos", result.Project!.Category);
        Assert.Equal(json, ProjectSerializer.Write(result.Project));
    }

    [Fact]
    public void Write_ProjectWithConfiguration_ReadsItBackUnchanged()
    {
        var project = new ProjectDocument
        {
            Name = "Configured",
            Configuration = new ProjectConfiguration
            {
                DefaultAssistant = "Writer",
                WidgetTimeoutSeconds = 30,
                Credentials = ["Local"],
                Assistants = ["Writer", "Critic"],
                Stores = [],
                Variables = [new("Region", "EMEA"), new("Year", "2026") { Type = VariableType.Number }],
            },
            Workflows = [new WorkflowDocument { Id = WorkflowDocument.MainId, Name = "Main" }],
        };

        var json = ProjectSerializer.Write(project);
        var result = ProjectSerializer.Read(json);

        Assert.True(result.Succeeded, Describe(result));
        Assert.Contains("\"widgetTimeoutSeconds\": 30", json, StringComparison.Ordinal);
        Assert.Equal(json, ProjectSerializer.Write(result.Project!));
        var configuration = result.Project!.Configuration!;
        Assert.Equal(("Writer", 30), (configuration.DefaultAssistant, configuration.WidgetTimeoutSeconds));
        Assert.Equal(["Writer", "Critic"], configuration.Assistants);
        Assert.Empty(configuration.Stores!);
        Assert.Equal([new("Region", "EMEA"), new("Year", "2026") { Type = VariableType.Number }], configuration.Variables);
    }

    [Fact]
    public void Write_ProjectWithAgents_ReadsThemBackUnchanged()
    {
        var analyst = new AgentDefinition
        {
            Name = "Analyst",
            Purpose = "Reads the numbers and says what they mean",
            Assistant = "Local Ollama",
            Model = "qwen3:4b",
            Role = "critic",
            RoleDials = new Dictionary<string, string> { ["harshness"] = "4" },
            Instructions = "Cite the table.\nNever guess.",
            Temperature = 0.2,
            Tools = ["totals", "find_order"],
            MaxOutputTokens = 800,
            MaxSteps = 5,
            MaxTokens = 20_000,
            AskBeforeEveryCall = true,
        };
        var project = new ProjectDocument
        {
            Name = "With agents",
            Configuration = new ProjectConfiguration { Agents = [analyst, new AgentDefinition { Name = "Bare" }] },
            Workflows = [new WorkflowDocument { Id = WorkflowDocument.MainId, Name = "Main" }],
        };

        var json = ProjectSerializer.Write(project);
        var result = ProjectSerializer.Read(json);

        Assert.True(result.Succeeded, Describe(result));
        Assert.Equal(json, ProjectSerializer.Write(result.Project!));
        var agents = result.Project!.Configuration!.Agents!;
        Assert.Equal(["Analyst", "Bare"], agents.Select(agent => agent.Name));
        Assert.True(agents[0].SameWorkAs(analyst));
        Assert.Equal((analyst.Purpose, true), (agents[0].Purpose, agents[0].AskBeforeEveryCall));
        Assert.Contains("    \"agents\": [\n      {\n        \"name\": \"Analyst\",", json, StringComparison.Ordinal);
        Assert.Contains("      {\n        \"name\": \"Bare\"\n      }", json, StringComparison.Ordinal);
        Assert.False(new ProjectConfiguration { Agents = [analyst] }.IsEmpty());
        Assert.True(new ProjectConfiguration { Agents = [] }.IsEmpty());
    }

    [Fact]
    public void Write_ProjectWithoutConfiguration_LeavesTheFieldOut()
    {
        var project = new ProjectDocument { Name = "Plain", Workflows = [new WorkflowDocument { Id = WorkflowDocument.MainId, Name = "Main" }] };

        Assert.DoesNotContain("configuration", ProjectSerializer.Write(project), StringComparison.Ordinal);
    }

    [Fact]
    public void Write_TextWithQuotesAndAccents_KeepsItReadable()
    {
        var project = new ProjectDocument
        {
            Name = "Café \"menu\" <draft> & co",
            Workflows = [new WorkflowDocument { Id = WorkflowDocument.MainId, Name = "Main" }],
        };

        var json = ProjectSerializer.Write(project);

        Assert.Contains("\"name\": \"Café \\\"menu\\\" <draft> & co\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Read_CommentsTrailingCommasAndCrLf_AreAccepted()
    {
        const string json = "// written by hand\r\n{\r\n  \"format\": \"flowchemy.project\", /* inline note */\r\n"
            + "  \"formatVersion\": 1,\r\n  \"name\": \"Lenient\",\r\n"
            + "  \"workflows\": [\r\n    { \"id\": \"main\", \"name\": \"Main\", \"widgets\": [], \"links\": [], },\r\n  ],\r\n}\r\n";

        var result = ProjectSerializer.Read(json);

        Assert.True(result.Succeeded, Describe(result));
        Assert.Equal("Lenient", result.Project!.Name);
        Assert.DoesNotContain("\r", ProjectSerializer.Write(result.Project), StringComparison.Ordinal);
    }

    [Fact]
    public void Read_ByteOrderMark_IsIgnored()
    {
        var result = ProjectSerializer.Read("﻿" + Fixtures.Read(Fixtures.HelloWorld));

        Assert.True(result.Succeeded, Describe(result));
    }

    [Fact]
    public void Read_FileLargerThanLimit_ReportsFch1004()
    {
        var result = ProjectSerializer.Read(Fixtures.Read(Fixtures.HelloWorld), new ProjectReadOptions { MaxBytes = 100 });

        Assert.Null(result.Project);
        var issue = Assert.Single(result.Issues);
        Assert.Equal(IssueCodes.TooLargeOrTooDeep, issue.Code);
        Assert.Equal(IssueSeverity.Error, issue.Severity);
    }

    [Theory]
    [InlineData(0, 500, 2000, "workflows")]
    [InlineData(100, 1, 2000, "workflows[0].widgets")]
    [InlineData(100, 500, 0, "workflows[0].links")]
    public void Read_MoreThanTheCountLimits_ReportsFch1004AtTheList(int workflows, int widgets, int links, string path)
    {
        var options = new ProjectReadOptions { MaxWorkflows = workflows, MaxWidgetsPerWorkflow = widgets, MaxLinksPerWorkflow = links };

        var result = ProjectSerializer.Read(Fixtures.Read(Fixtures.HelloWorld), options);

        Assert.Null(result.Project);
        var issue = Assert.Single(result.Issues);
        Assert.Equal((IssueCodes.TooLargeOrTooDeep, IssueSeverity.Error, path), (issue.Code, issue.Severity, issue.Path));
        Assert.Contains("reads at most", issue.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Read_AtTheCountLimits_Succeeds()
    {
        var project = ProjectSerializer.Read(Fixtures.Read(Fixtures.HelloWorld)).Project!;
        var workflow = project.Workflows[0];
        var options = new ProjectReadOptions
        {
            MaxWorkflows = project.Workflows.Count,
            MaxWidgetsPerWorkflow = workflow.Widgets.Count,
            MaxLinksPerWorkflow = workflow.Links.Count,
        };

        Assert.True(ProjectSerializer.Read(Fixtures.Read(Fixtures.HelloWorld), options).Succeeded);
    }

    [Fact]
    public void Read_MoreProblemsThanTheLimit_ListsTheFirstAndSumsUpTheRest()
    {
        var widgets = string.Join(",", Enumerable.Range(0, 30).Select(i => $$$"""{"id":"Bad id {{{i}}}","type":"flowchemy.text-input","version":1,"position":{"x":0,"y":0}}"""));
        var json = $$"""{"format":"flowchemy.project","formatVersion":1,"name":"Broken","workflows":[{"id":"main","name":"Main","widgets":[{{widgets}}],"links":[]}]}""";

        var result = ProjectSerializer.Read(json, new ProjectReadOptions { MaxIssues = 5 });

        Assert.Equal(6, result.Issues.Count);
        Assert.All(result.Issues.Take(5), issue => Assert.Equal(IssueCodes.InvalidId, issue.Code));
        var summary = result.Issues[5];
        Assert.Equal((IssueCodes.TooLargeOrTooDeep, IssueSeverity.Error), (summary.Code, summary.Severity));
        Assert.Equal("There are 25 more problems, not listed.", summary.Message);
    }

    [Fact]
    public void CapIssues_OnlyWarningsPastTheLimit_SumsThemUpAsAWarning()
    {
        List<ValidationIssue> issues = [ValidationIssue.Error(IssueCodes.InvalidId, "first"), .. Enumerable.Range(0, 3).Select(i => ValidationIssue.Warning(IssueCodes.UnknownField, $"w{i}"))];

        new ProjectReadOptions { MaxIssues = 2 }.CapIssues(issues);

        Assert.Equal(3, issues.Count);
        Assert.Equal((IssueCodes.TooLargeOrTooDeep, IssueSeverity.Warning, "There are 2 more problems, not listed."), (issues[2].Code, issues[2].Severity, issues[2].Message));
    }

    [Fact]
    public void Default_CountLimits_MatchTheEditor()
    {
        var options = ProjectReadOptions.Default;

        Assert.Equal((100, 500, 2000, 200), (options.MaxWorkflows, options.MaxWidgetsPerWorkflow, options.MaxLinksPerWorkflow, options.MaxIssues));
    }

    [Fact]
    public void Read_SixtyFourLevelsDeep_IsAccepted()
    {
        var nested = new string('[', 63) + new string(']', 63);
        var json = $$"""
            { "format": "flowchemy.project", "formatVersion": 1, "name": "Deep", "deep": {{nested}},
              "workflows": [ { "id": "main", "name": "Main", "widgets": [], "links": [] } ] }
            """;

        var result = ProjectSerializer.Read(json);

        Assert.True(result.Succeeded, Describe(result));
        Assert.Equal(IssueCodes.UnknownField, Assert.Single(result.Issues).Code);
    }

    [Fact]
    public void Read_InvalidJson_ReportsLineAndColumn()
    {
        var issue = Assert.Single(ProjectSerializer.Read(Fixtures.ReadBroken(IssueCodes.InvalidJson)).Issues);

        Assert.Equal(IssueCodes.InvalidJson, issue.Code);
        Assert.Equal(3, issue.Line);
        Assert.Equal(3, issue.Column);
        Assert.NotNull(issue.Recommendation);
        Assert.DoesNotContain("LineNumber", issue.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{ \"format\": ")]
    public void Read_IncompleteText_ReportsFch1001(string json)
    {
        var issue = Assert.Single(ProjectSerializer.Read(json).Issues);

        Assert.Equal(IssueCodes.InvalidJson, issue.Code);
    }

    [Fact]
    public void Read_DuplicatePropertyName_ReportsFch1001()
    {
        const string json = """
            { "format": "flowchemy.project", "format": "flowchemy.project", "formatVersion": 1, "name": "Twice",
              "workflows": [ { "id": "main", "name": "Main", "widgets": [], "links": [] } ] }
            """;

        var issue = Assert.Single(ProjectSerializer.Read(json).Issues);

        Assert.Equal(IssueCodes.InvalidJson, issue.Code);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("\"flowchemy.project\"")]
    public void Read_RootIsNotAnObject_ReportsFch1002(string json)
    {
        var issue = Assert.Single(ProjectSerializer.Read(json).Issues);

        Assert.Equal(IssueCodes.NotANeuRailFile, issue.Code);
        Assert.Equal("format", issue.Path);
    }

    [Theory]
    [InlineData(IssueCodes.InvalidJson, null)]
    [InlineData(IssueCodes.NotANeuRailFile, "format")]
    [InlineData(IssueCodes.UnsupportedFormatVersion, "formatVersion")]
    [InlineData(IssueCodes.TooLargeOrTooDeep, null)]
    [InlineData(IssueCodes.RequiredFieldMissing, "name")]
    [InlineData(IssueCodes.DuplicateId, "workflows[0].widgets[1].id")]
    [InlineData(IssueCodes.InvalidId, "workflows[0].widgets[0].id")]
    [InlineData(IssueCodes.InvalidLink, "workflows[0].links[0].from")]
    [InlineData(IssueCodes.LinkToUnknownWidget, "workflows[0].links[0].to")]
    [InlineData(IssueCodes.UnknownField, "colour")]
    [InlineData(IssueCodes.InvalidFieldValue, "workflows")]
    [InlineData(IssueCodes.FrameWidgetUnknown, "workflows[0].frames[0].widgets[0]")]
    [InlineData(IssueCodes.FrameOverlap, "workflows[0].frames[1].widgets[0]")]
    public void Read_BrokenFixture_ReportsItsCodeAtItsPath(string code, string? path)
    {
        var result = ProjectSerializer.Read(Fixtures.ReadBroken(code));

        Assert.Contains(result.Issues, issue => issue.Code == code && issue.Path == path);
        Assert.Equal(code == IssueCodes.UnknownField, result.Succeeded);
    }

    private static string Describe(ProjectReadResult result) =>
        string.Join("; ", result.Issues.Select(issue => $"{issue.Code} {issue.Path}: {issue.Message}"));
}
