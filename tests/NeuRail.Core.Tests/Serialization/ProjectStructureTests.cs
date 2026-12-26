using System.Text.Json.Nodes;
using NeuRail.Core.Model;
using NeuRail.Core.Serialization;
using NeuRail.Core.Validation;

namespace NeuRail.Core.Tests.Serialization;

/// <summary>Each case breaks one rule of a minimal valid project and expects one issue code at one path.</summary>
public sealed class ProjectStructureTests
{
    private const string Minimal = """
        {
          "format": "flowchemy.project",
          "formatVersion": 1,
          "name": "Minimal",
          "workflows": [
            {
              "id": "main",
              "name": "Main",
              "widgets": [
                { "id": "a", "type": "test.source", "version": 1, "position": { "x": 0, "y": 0 } },
                { "id": "b", "type": "test.sink", "version": 1, "position": { "x": 1, "y": 1 } }
              ],
              "links": [ { "from": "a.out", "to": "b.in" } ]
            }
          ]
        }
        """;

    private static readonly Dictionary<string, (Action<JsonObject> Break, string Code, string Path)> Errors = new()
    {
        ["format missing"] = (p => p.Remove("format"), IssueCodes.NotANeuRailFile, "format"),
        ["format of another tool"] = (p => p["format"] = "flowise", IssueCodes.NotANeuRailFile, "format"),
        ["format not text"] = (p => p["format"] = 1, IssueCodes.NotANeuRailFile, "format"),
        ["format version newer"] = (p => p["formatVersion"] = 2, IssueCodes.UnsupportedFormatVersion, "formatVersion"),
        ["format version missing"] = (p => p.Remove("formatVersion"), IssueCodes.RequiredFieldMissing, "formatVersion"),
        ["format version zero"] = (p => p["formatVersion"] = 0, IssueCodes.InvalidFieldValue, "formatVersion"),
        ["format version fractional"] = (p => p["formatVersion"] = 1.5, IssueCodes.InvalidFieldValue, "formatVersion"),
        ["format version text"] = (p => p["formatVersion"] = "1", IssueCodes.InvalidFieldValue, "formatVersion"),
        ["name missing"] = (p => p.Remove("name"), IssueCodes.RequiredFieldMissing, "name"),
        ["name empty"] = (p => p["name"] = "", IssueCodes.RequiredFieldMissing, "name"),
        ["name not text"] = (p => p["name"] = 5, IssueCodes.InvalidFieldValue, "name"),
        ["name too long"] = (p => p["name"] = new string('x', 101), IssueCodes.InvalidFieldValue, "name"),
        ["description not text"] = (p => p["description"] = 5, IssueCodes.InvalidFieldValue, "description"),
        ["category not text"] = (p => p["category"] = 5, IssueCodes.InvalidFieldValue, "category"),
        ["category too long"] = (p => p["category"] = new string('x', 51), IssueCodes.InvalidFieldValue, "category"),
        ["configuration not object"] = (p => p["configuration"] = "all", IssueCodes.InvalidFieldValue, "configuration"),
        ["default assistant not text"] = (p => p["configuration"] = new JsonObject { ["defaultAssistant"] = 5 }, IssueCodes.InvalidFieldValue, "configuration.defaultAssistant"),
        ["default assistant too long"] = (p => p["configuration"] = new JsonObject { ["defaultAssistant"] = new string('x', 101) }, IssueCodes.InvalidFieldValue, "configuration.defaultAssistant"),
        ["widget timeout zero"] = (p => p["configuration"] = new JsonObject { ["widgetTimeoutSeconds"] = 0 }, IssueCodes.InvalidFieldValue, "configuration.widgetTimeoutSeconds"),
        ["widget timeout over an hour"] = (p => p["configuration"] = new JsonObject { ["widgetTimeoutSeconds"] = 3601 }, IssueCodes.InvalidFieldValue, "configuration.widgetTimeoutSeconds"),
        ["widget timeout fractional"] = (p => p["configuration"] = new JsonObject { ["widgetTimeoutSeconds"] = 1.5 }, IssueCodes.InvalidFieldValue, "configuration.widgetTimeoutSeconds"),
        ["widget timeout text"] = (p => p["configuration"] = new JsonObject { ["widgetTimeoutSeconds"] = "60" }, IssueCodes.InvalidFieldValue, "configuration.widgetTimeoutSeconds"),
        ["credentials not array"] = (p => p["configuration"] = new JsonObject { ["credentials"] = "Local" }, IssueCodes.InvalidFieldValue, "configuration.credentials"),
        ["assistants with a number"] = (p => p["configuration"] = new JsonObject { ["assistants"] = new JsonArray(1) }, IssueCodes.InvalidFieldValue, "configuration.assistants"),
        ["stores with an empty name"] = (p => p["configuration"] = new JsonObject { ["stores"] = new JsonArray("") }, IssueCodes.InvalidFieldValue, "configuration.stores"),
        ["stores too many"] = (p => p["configuration"] = new JsonObject { ["stores"] = new JsonArray([.. Enumerable.Range(0, 201).Select(i => (JsonNode)$"s{i}")]) }, IssueCodes.InvalidFieldValue, "configuration.stores"),
        ["variables not a list"] = (p => p["configuration"] = new JsonObject { ["variables"] = "x" }, IssueCodes.InvalidFieldValue, "configuration.variables"),
        ["variables too many"] = (p => p["configuration"] = new JsonObject { ["variables"] = new JsonArray([.. Enumerable.Range(0, 101).Select(i => (JsonNode)new JsonObject { ["name"] = $"V{i}", ["value"] = "1" })]) }, IssueCodes.TooLargeOrTooDeep, "configuration.variables"),
        ["variable twice"] = (p => p["configuration"] = Variables(("Region", "1"), ("region", "2")), IssueCodes.InvalidFieldValue, "configuration.variables"),
        ["variable with a wrong name"] = (p => p["configuration"] = Variables(("a b", "1")), IssueCodes.InvalidFieldValue, "configuration.variables[0]"),
        ["variable that refers"] = (p => p["configuration"] = Variables(("Region", "$api:Key")), IssueCodes.InvalidFieldValue, "configuration.variables[0]"),
        ["agents that are no list"] = (p => p["configuration"] = new JsonObject { ["agents"] = "Analyst" }, IssueCodes.InvalidFieldValue, "configuration.agents"),
        ["agent that is no object"] = (p => p["configuration"] = new JsonObject { ["agents"] = new JsonArray("Analyst") }, IssueCodes.InvalidFieldValue, "configuration.agents[0]"),
        ["agent with a setting of the wrong kind"] = (p => p["configuration"] = Agents(new JsonObject { ["name"] = "Analyst", ["temperature"] = "hot" }), IssueCodes.InvalidFieldValue, "configuration.agents[0]"),
        ["agent without a name"] = (p => p["configuration"] = Agents(new JsonObject { ["assistant"] = "Local" }), IssueCodes.InvalidFieldValue, "configuration.agents[0]"),
        ["agent with an unknown role"] = (p => p["configuration"] = Agents(new JsonObject { ["name"] = "Analyst", ["role"] = "wizard" }), IssueCodes.InvalidFieldValue, "configuration.agents[0]"),
        ["agent with a secret in its instructions"] = (p => p["configuration"] = Agents(new JsonObject { ["name"] = "Analyst", ["instructions"] = "The key is sk-abcdefghijklmnopqrstuvwx." }), IssueCodes.InvalidFieldValue, "configuration.agents[0]"),
        ["agent twice"] = (p => p["configuration"] = Agents(new JsonObject { ["name"] = "Analyst" }, new JsonObject { ["name"] = "ANALYST" }), IssueCodes.InvalidFieldValue, "configuration.agents"),
        ["too many agents"] = (p => p["configuration"] = Agents([.. Enumerable.Range(0, 201).Select(i => new JsonObject { ["name"] = $"A{i}" })]), IssueCodes.TooLargeOrTooDeep, "configuration.agents"),
        ["variable with a secret"] = (p => p["configuration"] = Variables(("Region", "sk-abcdefghijklmnopqrstuvwx")), IssueCodes.SecretInProperty, "configuration.variables[0]"),
        ["variable without a value"] = (p => p["configuration"] = new JsonObject { ["variables"] = new JsonArray(new JsonObject { ["name"] = "Region" }) }, IssueCodes.InvalidFieldValue, "configuration.variables[0].value"),
        ["variable of an unknown type"] = (p => p["configuration"] = new JsonObject { ["variables"] = new JsonArray(new JsonObject { ["name"] = "Region", ["type"] = "date", ["value"] = "1" }) }, IssueCodes.InvalidFieldValue, "configuration.variables[0].type"),
        ["schema not text"] = (p => p["$schema"] = 5, IssueCodes.InvalidFieldValue, "$schema"),
        ["workflows missing"] = (p => p.Remove("workflows"), IssueCodes.RequiredFieldMissing, "workflows"),
        ["workflows empty"] = (p => p["workflows"] = new JsonArray(), IssueCodes.RequiredFieldMissing, "workflows"),
        ["workflows not array"] = (p => p["workflows"] = "main", IssueCodes.InvalidFieldValue, "workflows"),
        ["workflow not object"] = (p => p["workflows"]!.AsArray()[0] = 5, IssueCodes.InvalidFieldValue, "workflows[0]"),
        ["workflow id missing"] = (p => Workflow(p).Remove("id"), IssueCodes.RequiredFieldMissing, "workflows[0].id"),
        ["workflow id invalid"] = (p => Workflow(p)["id"] = "Main Flow", IssueCodes.InvalidId, "workflows[0].id"),
        ["workflow id twice"] = (p => p["workflows"]!.AsArray().Add(Workflow(p).DeepClone()), IssueCodes.DuplicateId, "workflows[1].id"),
        ["workflow name missing"] = (p => Workflow(p).Remove("name"), IssueCodes.RequiredFieldMissing, "workflows[0].name"),
        ["widgets missing"] = (p => Workflow(p).Remove("widgets"), IssueCodes.RequiredFieldMissing, "workflows[0].widgets"),
        ["links not array"] = (p => Workflow(p)["links"] = new JsonObject(), IssueCodes.InvalidFieldValue, "workflows[0].links"),
        ["widget not object"] = (p => Workflow(p)["widgets"]!.AsArray()[0] = "a", IssueCodes.InvalidFieldValue, "workflows[0].widgets[0]"),
        ["widget id twice"] = (p => Widget(p, 1)["id"] = "a", IssueCodes.DuplicateId, "workflows[0].widgets[1].id"),
        ["widget type missing"] = (p => Widget(p, 0).Remove("type"), IssueCodes.RequiredFieldMissing, "workflows[0].widgets[0].type"),
        ["widget version zero"] = (p => Widget(p, 0)["version"] = 0, IssueCodes.InvalidFieldValue, "workflows[0].widgets[0].version"),
        ["widget label not text"] = (p => Widget(p, 0)["label"] = 5, IssueCodes.InvalidFieldValue, "workflows[0].widgets[0].label"),
        ["widget position missing"] = (p => Widget(p, 0).Remove("position"), IssueCodes.RequiredFieldMissing, "workflows[0].widgets[0].position"),
        ["widget position not object"] = (p => Widget(p, 0)["position"] = "here", IssueCodes.InvalidFieldValue, "workflows[0].widgets[0].position"),
        ["widget position x not number"] = (p => Widget(p, 0)["position"]!["x"] = "left", IssueCodes.InvalidFieldValue, "workflows[0].widgets[0].position.x"),
        ["widget properties not object"] = (p => Widget(p, 0)["properties"] = new JsonArray(), IssueCodes.InvalidFieldValue, "workflows[0].widgets[0].properties"),
        ["link not object"] = (p => Workflow(p)["links"]!.AsArray()[0] = "a.out", IssueCodes.InvalidFieldValue, "workflows[0].links[0]"),
        ["link from missing"] = (p => FirstLink(p).Remove("from"), IssueCodes.RequiredFieldMissing, "workflows[0].links[0].from"),
        ["link to not text"] = (p => FirstLink(p)["to"] = 5, IssueCodes.InvalidFieldValue, "workflows[0].links[0].to"),
        ["link without dot"] = (p => FirstLink(p)["from"] = "a-out", IssueCodes.InvalidLink, "workflows[0].links[0].from"),
        ["link to capitalized port"] = (p => FirstLink(p)["to"] = "b.In", IssueCodes.InvalidLink, "workflows[0].links[0].to"),
        ["link to unknown widget"] = (p => FirstLink(p)["to"] = "zz.in", IssueCodes.LinkToUnknownWidget, "workflows[0].links[0].to"),
        ["inputs not object"] = (p => Widget(p, 1)["inputs"] = new JsonArray(), IssueCodes.InvalidFieldValue, "workflows[0].widgets[1].inputs"),
        ["input port invalid"] = (p => Widget(p, 1)["inputs"] = new JsonObject { ["In Put"] = new JsonObject() }, IssueCodes.InvalidFieldValue, "workflows[0].widgets[1].inputs.In Put"),
        ["input settings not object"] = (p => Widget(p, 1)["inputs"] = new JsonObject { ["in"] = 5 }, IssueCodes.InvalidFieldValue, "workflows[0].widgets[1].inputs.in"),
        ["input settings null"] = (p => Widget(p, 1)["inputs"] = new JsonObject { ["in"] = null }, IssueCodes.InvalidFieldValue, "workflows[0].widgets[1].inputs.in"),
        ["input names not array"] = (p => Input(p)["names"] = "tone", IssueCodes.InvalidFieldValue, "workflows[0].widgets[1].inputs.in.names"),
        ["input name not text"] = (p => Input(p)["names"] = new JsonArray(5), IssueCodes.InvalidFieldValue, "workflows[0].widgets[1].inputs.in.names[0]"),
        ["input name invalid"] = (p => Input(p)["names"] = new JsonArray("Tone"), IssueCodes.InvalidFieldValue, "workflows[0].widgets[1].inputs.in.names[0]"),
        ["input name twice"] = (p => Input(p)["names"] = new JsonArray("tone", "tone"), IssueCodes.DuplicateId, "workflows[0].widgets[1].inputs.in.names[1]"),
        ["input combine unknown"] = (p => Input(p)["combine"] = "sum", IssueCodes.InvalidFieldValue, "workflows[0].widgets[1].inputs.in.combine"),
        ["input combine not text"] = (p => Input(p)["combine"] = 1, IssueCodes.InvalidFieldValue, "workflows[0].widgets[1].inputs.in.combine"),
        ["input if source fails unknown"] = (p => Input(p)["ifSourceFails"] = "retry", IssueCodes.InvalidFieldValue, "workflows[0].widgets[1].inputs.in.ifSourceFails"),
        ["collapsed null"] = (p => Widget(p, 1)["collapsed"] = null, IssueCodes.InvalidFieldValue, "workflows[0].widgets[1].collapsed"),
        ["project variable type null"] = (p => p["configuration"] = new JsonObject { ["variables"] = new JsonArray(new JsonObject { ["name"] = "A", ["type"] = null, ["value"] = "x" }) }, IssueCodes.InvalidFieldValue, "configuration.variables[0].type"),
        ["collapsed not yes or no"] = (p => Widget(p, 1)["collapsed"] = "yes", IssueCodes.InvalidFieldValue, "workflows[0].widgets[1].collapsed"),
        ["result not object"] = (p => Widget(p, 1)["result"] = "on", IssueCodes.InvalidFieldValue, "workflows[0].widgets[1].result"),
        ["result show not a choice"] = (p => Widget(p, 1)["result"] = new JsonObject { ["show"] = "yes" }, IssueCodes.InvalidFieldValue, "workflows[0].widgets[1].result.show"),
        ["result name not text"] = (p => Widget(p, 1)["result"] = new JsonObject { ["name"] = 5 }, IssueCodes.InvalidFieldValue, "workflows[0].widgets[1].result.name"),
        ["result name too long"] = (p => Widget(p, 1)["result"] = new JsonObject { ["name"] = new string('n', 201) }, IssueCodes.InvalidFieldValue, "workflows[0].widgets[1].result.name"),
        ["result outputs not object"] = (p => Widget(p, 1)["result"] = new JsonObject { ["outputs"] = new JsonArray() }, IssueCodes.InvalidFieldValue, "workflows[0].widgets[1].result.outputs"),
        ["result output name not text"] = (p => Widget(p, 1)["result"] = new JsonObject { ["outputs"] = new JsonObject { ["yes"] = null } }, IssueCodes.InvalidFieldValue, "workflows[0].widgets[1].result.outputs.yes"),
        ["result names too many outputs"] = (p => Widget(p, 1)["result"] = new JsonObject { ["outputs"] = new JsonObject(Enumerable.Range(0, ResultSettings.MaxOutputs + 1).Select(i => KeyValuePair.Create($"o{i}", (JsonNode?)JsonValue.Create("n")))) }, IssueCodes.TooLargeOrTooDeep, "workflows[0].widgets[1].result.outputs"),
        ["link name not text"] = (p => FirstLink(p)["name"] = 5, IssueCodes.InvalidFieldValue, "workflows[0].links[0].name"),
        ["link name undeclared"] = (p => { Input(p)["names"] = new JsonArray("tone"); FirstLink(p)["name"] = "mood"; }, IssueCodes.InvalidLink, "workflows[0].links[0].name"),
        ["link name without names"] = (p => FirstLink(p)["name"] = "tone", IssueCodes.InvalidLink, "workflows[0].links[0].name"),
        ["viewport not object"] = (p => Workflow(p)["viewport"] = "x", IssueCodes.InvalidFieldValue, "workflows[0].viewport"),
        ["viewport zoom missing"] = (p => Workflow(p)["viewport"] = new JsonObject { ["x"] = 0, ["y"] = 0 }, IssueCodes.RequiredFieldMissing, "workflows[0].viewport.zoom"),
        ["frames not array"] = (p => Workflow(p)["frames"] = "f", IssueCodes.InvalidFieldValue, "workflows[0].frames"),
        ["frame not object"] = (p => Workflow(p)["frames"] = new JsonArray(1), IssueCodes.InvalidFieldValue, "workflows[0].frames[0]"),
        ["frame id invalid"] = (p => Frames(p, f => f["id"] = "F 1"), IssueCodes.InvalidId, "workflows[0].frames[0].id"),
        ["frame owner missing"] = (p => Frames(p, f => f.Remove("owner")), IssueCodes.RequiredFieldMissing, "workflows[0].frames[0].owner"),
        ["frame owner unknown"] = (p => Frames(p, f => f["owner"] = "ghost"), IssueCodes.FrameWidgetUnknown, "workflows[0].frames[0].owner"),
        ["frame member unknown"] = (p => Frames(p, f => f["widgets"] = new JsonArray("ghost")), IssueCodes.FrameWidgetUnknown, "workflows[0].frames[0].widgets[0]"),
        ["frame member not text"] = (p => Frames(p, f => f["widgets"] = new JsonArray(1)), IssueCodes.InvalidFieldValue, "workflows[0].frames[0].widgets[0]"),
        ["frame holds its owner"] = (p => Frames(p, f => f["widgets"] = new JsonArray("a")), IssueCodes.FrameOverlap, "workflows[0].frames[0].widgets[0]"),
        ["frame size zero"] = (p => Frames(p, f => f["size"] = new JsonObject { ["width"] = 0, ["height"] = 10 }), IssueCodes.InvalidFieldValue, "workflows[0].frames[0].size.width"),
        ["frame lists too many widgets"] = (p => Frames(p, f => f["widgets"] = new JsonArray([.. Enumerable.Range(0, 501).Select(_ => (JsonNode?)JsonValue.Create("b"))])), IssueCodes.TooLargeOrTooDeep, "workflows[0].frames[0].widgets"),
        ["frame size huge"] = (p => Frames(p, f => f["size"] = new JsonObject { ["width"] = 10, ["height"] = 1e9 }), IssueCodes.InvalidFieldValue, "workflows[0].frames[0].size.height"),
        ["frame position missing"] = (p => Frames(p, f => f.Remove("position")), IssueCodes.RequiredFieldMissing, "workflows[0].frames[0].position"),
        ["frames with one id twice"] = (p => Workflow(p)["frames"] = new JsonArray(Frame("f", "a", []), Frame("f", "b", [])), IssueCodes.DuplicateId, "workflows[0].frames[1].id"),
        ["widget in two frames"] = (p => Workflow(p)["frames"] = new JsonArray(Frame("f", "a", ["b"]), Frame("g", "c", ["b"])), IssueCodes.FrameOverlap, "workflows[0].frames[1].widgets[0]"),
        ["owner owns two frames"] = (p => Workflow(p)["frames"] = new JsonArray(Frame("f", "a", []), Frame("g", "a", [])), IssueCodes.FrameOverlap, "workflows[0].frames[1].owner"),
        ["frames nested"] = (p => Workflow(p)["frames"] = new JsonArray(Frame("f", "a", ["b"]), Frame("g", "b", [])), IssueCodes.FrameOverlap, "workflows[0].frames[1].owner"),
        ["frames too many"] = (p => Workflow(p)["frames"] = new JsonArray([.. Enumerable.Range(0, 51).Select(i => (JsonNode)Frame($"f{i}", "a", []))]), IssueCodes.TooLargeOrTooDeep, "workflows[0].frames"),
    };

    // One frame owned by "a" around nothing, changed by the case.
    private static void Frames(JsonObject project, Action<JsonObject> change)
    {
        var frame = Frame("f", "a", []);
        change(frame);
        Workflow(project)["frames"] = new JsonArray(frame);
    }

    private static JsonObject Frame(string id, string owner, string[] widgets) => new()
    {
        ["id"] = id,
        ["owner"] = owner,
        ["position"] = new JsonObject { ["x"] = 0, ["y"] = 0 },
        ["size"] = new JsonObject { ["width"] = 300, ["height"] = 200 },
        ["widgets"] = new JsonArray([.. widgets.Select(widget => (JsonNode)widget)]),
    };

    private static readonly Dictionary<string, (Action<JsonObject> Extend, string Path)> UnknownFields = new()
    {
        ["project"] = (p => p["colour"] = "blue", "colour"),
        ["workflow"] = (p => Workflow(p)["notes"] = "x", "workflows[0].notes"),
        ["widget"] = (p => Widget(p, 0)["colour"] = "blue", "workflows[0].widgets[0].colour"),
        ["position"] = (p => Widget(p, 0)["position"]!["z"] = 1, "workflows[0].widgets[0].position.z"),
        ["link"] = (p => FirstLink(p)["kind"] = "data", "workflows[0].links[0].kind"),
        ["input settings"] = (p => Input(p)["merge"] = true, "workflows[0].widgets[1].inputs.in.merge"),
        ["viewport"] = (p => Workflow(p)["viewport"] = new JsonObject { ["x"] = 0, ["y"] = 0, ["zoom"] = 1, ["angle"] = 0 }, "workflows[0].viewport.angle"),
        ["frame"] = (p => Frames(p, f => f["colour"] = "blue"), "workflows[0].frames[0].colour"),
        ["agent"] = (p => p["configuration"] = Agents(new JsonObject { ["name"] = "Analyst", ["apiKey"] = "x" }), "configuration.agents[0].apiKey"),
        ["frame size"] = (p => Frames(p, f => f["size"]!["depth"] = 1), "workflows[0].frames[0].size.depth"),
    };

    public static TheoryData<string> ErrorCases => new(Errors.Keys);

    public static TheoryData<string> UnknownFieldCases => new(UnknownFields.Keys);

    [Fact]
    public void Read_MinimalProjectWithOptionalFields_Succeeds()
    {
        var project = Parse();
        project["description"] = "All optional fields set";
        project["category"] = new string('c', 50);
        project["exportedAt"] = "2026-11-20T09:30:00Z";
        project["exportedBy"] = "NeuRail tests";
        Widget(project, 0)["label"] = "Source";
        Widget(project, 0)["properties"] = new JsonObject { ["anything"] = new JsonArray(1, "two") };
        Workflow(project)["viewport"] = new JsonObject { ["x"] = -10.5, ["y"] = 20, ["zoom"] = 0.75 };

        var result = ProjectSerializer.Read(project.ToJsonString());

        Assert.True(result.Succeeded, string.Join("; ", result.Issues.Select(issue => issue.Message)));
        Assert.Empty(result.Issues);
    }

    [Fact]
    public void Read_NamedInputsWithCombineAndIfSourceFails_SucceedsAndKeepsThem()
    {
        var project = Parse();
        Input(project)["names"] = new JsonArray("greeting", "tone");
        Input(project)["combine"] = "mergeByName";
        Input(project)["ifSourceFails"] = "continue";
        FirstLink(project)["name"] = "tone";
        Workflow(project)["links"]!.AsArray().Add(new JsonObject { ["from"] = "a.out", ["to"] = "b.in", ["name"] = "greeting" });

        var result = ProjectSerializer.Read(project.ToJsonString());

        Assert.True(result.Succeeded, string.Join("; ", result.Issues.Select(issue => issue.Message)));
        Assert.Empty(result.Issues);
        var workflow = result.Project!.Workflows[0];
        var settings = workflow.Widgets[1].Inputs!["in"];
        Assert.Equal(["greeting", "tone"], settings.Names);
        Assert.Equal((Core.Model.InputCombine.MergeByName, Core.Model.SourceFailure.Continue), (settings.Combine, settings.IfSourceFails));
        Assert.Equal(["tone", "greeting"], workflow.Links.Select(link => link.Name));
    }

    [Theory]
    [MemberData(nameof(ErrorCases))]
    public void Read_BrokenStructure_ReportsErrorAtPath(string caseName)
    {
        var (breakIt, code, path) = Errors[caseName];
        var project = Parse();
        breakIt(project);

        var result = ProjectSerializer.Read(project.ToJsonString());

        Assert.False(result.Succeeded);
        Assert.Contains(result.Issues, issue => issue.Code == code && issue.Path == path && issue.Severity == IssueSeverity.Error);
    }

    [Theory]
    [MemberData(nameof(UnknownFieldCases))]
    public void Read_UnknownField_WarnsAndStillSucceeds(string caseName)
    {
        var (extend, path) = UnknownFields[caseName];
        var project = Parse();
        extend(project);

        var result = ProjectSerializer.Read(project.ToJsonString());

        Assert.True(result.Succeeded);
        var issue = Assert.Single(result.Issues);
        Assert.Equal(IssueCodes.UnknownField, issue.Code);
        Assert.Equal(IssueSeverity.Warning, issue.Severity);
        Assert.Equal(path, issue.Path);
    }

    private static JsonObject Parse() => JsonNode.Parse(Minimal)!.AsObject();

    private static JsonObject Workflow(JsonObject project) => project["workflows"]![0]!.AsObject();

    private static JsonObject Widget(JsonObject project, int index) => Workflow(project)["widgets"]![index]!.AsObject();

    private static JsonObject Input(JsonObject project)
    {
        var widget = Widget(project, 1);
        if (widget["inputs"] is not JsonObject inputs)
        {
            widget["inputs"] = inputs = new JsonObject { ["in"] = new JsonObject() };
        }

        return inputs["in"]!.AsObject();
    }

    private static JsonObject FirstLink(JsonObject project) => Workflow(project)["links"]![0]!.AsObject();

    private static JsonObject Agents(params JsonObject[] agents) => new() { ["agents"] = new JsonArray([.. agents]) };

    private static JsonObject Variables(params (string Name, string Value)[] variables) =>
        new() { ["variables"] = new JsonArray([.. variables.Select(variable => (JsonNode)new JsonObject { ["name"] = variable.Name, ["value"] = variable.Value })]) };
}
