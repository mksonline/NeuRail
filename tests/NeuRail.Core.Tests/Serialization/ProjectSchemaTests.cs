using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using NeuRail.Core.Model;
using NeuRail.Core.Serialization;
using NeuRail.Core.Variables;

namespace NeuRail.Core.Tests.Serialization;

/// <summary>
/// <c>docs/schema/flowchemy-project.schema.json</c> stays in step with the model: the same fields at every level, the same
/// choices and limits, and the exports' <c>$schema</c> pointing at it.
/// </summary>
public sealed class ProjectSchemaTests
{
    private static readonly JsonObject Schema = (JsonObject)JsonNode.Parse(File.ReadAllText(SchemaPath()))!;

    public static TheoryData<string, Type> Levels => new()
    {
        { "#", typeof(ProjectDocument) },
        { "configuration", typeof(ProjectConfiguration) },
        { "projectVariable", typeof(ProjectVariable) },
        { "agent", typeof(AgentDefinition) },
        { "workflow", typeof(WorkflowDocument) },
        { "widget", typeof(WidgetNode) },
        { "inputSettings", typeof(InputSettings) },
        { "result", typeof(ResultSettings) },
        { "link", typeof(Link) },
        { "position", typeof(Position) },
        { "viewport", typeof(Viewport) },
        { "frame", typeof(Frame) },
        { "size", typeof(CanvasSize) },
    };

    [Theory]
    [MemberData(nameof(Levels))]
    public void Schema_Level_HasExactlyTheModelsFields(string level, Type type)
    {
        // The fields the file holds: a member the serializer never writes or reads, such as an agent's computed Steps, is none.
        var model = NeuRailJsonContext.Default.GetTypeInfo(type)!.Properties.Where(property => property.Get is not null || property.Set is not null)
            .Select(property => property.Name).Order(StringComparer.Ordinal);

        var schema = Properties(level).Select(pair => pair.Key).Order(StringComparer.Ordinal);

        Assert.Equal(model, schema);
    }

    [Theory]
    [InlineData("combine", typeof(InputCombine))]
    [InlineData("ifSourceFails", typeof(SourceFailure))]
    public void Schema_Choice_ListsEveryEnumValue(string field, Type enumType)
    {
        var values = Enum.GetNames(enumType).Select(name => enumType.GetField(name)!.GetCustomAttributes(typeof(JsonStringEnumMemberNameAttribute), false)
            .Cast<JsonStringEnumMemberNameAttribute>().Single().Name);

        Assert.Equal(values, Properties("inputSettings")[field]!["enum"]!.AsArray().Select(value => value!.GetValue<string>()));
    }

    [Fact]
    public void Schema_Limits_MatchTheModel()
    {
        var project = Properties("#");

        Assert.Equal(ProjectDocument.FormatName, project["format"]!["const"]!.GetValue<string>());
        Assert.Equal(ProjectDocument.CurrentFormatVersion, project["formatVersion"]!["maximum"]!.GetValue<int>());
        Assert.Equal(ProjectDocument.MaxCategoryLength, project["category"]!["maxLength"]!.GetValue<int>());
        Assert.Equal(ProjectDocument.SchemaUrl, Schema["$id"]!.GetValue<string>());
        var configuration = Properties("configuration");
        Assert.Equal(ProjectConfiguration.MaxWidgetTimeoutSeconds, configuration["widgetTimeoutSeconds"]!["maximum"]!.GetValue<int>());
        Assert.Equal(ProjectConfiguration.MaxNameLength, configuration["defaultAssistant"]!["maxLength"]!.GetValue<int>());
        var names = (JsonObject)Schema["$defs"]!["names"]!;
        Assert.Equal(ProjectVariable.MaxPerProject, configuration["variables"]!["maxItems"]!.GetValue<int>());
        Assert.Equal(VariableTypes.MaxLongLength, Properties("projectVariable")["value"]!["maxLength"]!.GetValue<int>());
        Assert.All(Properties("projectVariable")["type"]!["enum"]!.AsArray(), name => Assert.NotNull(VariableTypes.FromJsonName(name!.GetValue<string>())));
        Assert.Equal(ProjectConfiguration.MaxNames, names["maxItems"]!.GetValue<int>());
        var agent = Properties("agent");
        Assert.Equal(AgentDefinition.MaxPerProject, configuration["agents"]!["maxItems"]!.GetValue<int>());
        Assert.Equal(
            (AgentDefinition.MaxNameLength, AgentDefinition.MaxPurposeLength, AgentDefinition.MaxModelLength, AgentDefinition.MaxInstructionsLength, ProjectConfiguration.MaxNameLength),
            (Max(agent, "name", "maxLength"), Max(agent, "purpose", "maxLength"), Max(agent, "model", "maxLength"), Max(agent, "instructions", "maxLength"), Max(agent, "assistant", "maxLength")));
        Assert.Equal((AgentDefinition.MostSteps, AgentDefinition.FewestTokens, AgentDefinition.MostTokens), (Max(agent, "maxSteps", "maximum"), Max(agent, "maxTokens", "minimum"), Max(agent, "maxTokens", "maximum")));
        Assert.Equal(Core.Widgets.ToolRef.MaxPerWidget, Max(agent, "tools", "maxItems"));

        static int Max(JsonObject level, string field, string limit) => level[field]![limit]!.GetValue<int>();
        Assert.Equal(ProjectConfiguration.MaxNameLength, names["items"]!["maxLength"]!.GetValue<int>());
    }

    [Theory]
    [InlineData("id", "llm-2", true)]
    [InlineData("id", "LLM", false)]
    [InlineData("portId", "prompt", true)]
    [InlineData("portId", "Prompt", false)]
    [InlineData("portAddress", "llm-2.prompt", true)]
    [InlineData("portAddress", "llm.prompt.x", false)]
    public void Schema_Pattern_AgreesWithTheIdRules(string definition, string value, bool valid)
    {
        var pattern = Schema["$defs"]![definition]!["pattern"]!.GetValue<string>();

        Assert.Equal(valid, System.Text.RegularExpressions.Regex.IsMatch(value, pattern));
        Assert.Equal(valid, ReaderAccepts(definition, value));
    }

    // Whether the reader itself takes the value as a widget id, an input port id or a link end.
    private static bool ReaderAccepts(string definition, string value)
    {
        var (id, port, from) = definition switch
        {
            "id" => (value, "input", value + ".text"),
            "portId" => ("a", value, "a.text"),
            _ => (value.Split('.')[0], "input", value),
        };
        var json = new JsonObject
        {
            ["format"] = ProjectDocument.FormatName,
            ["formatVersion"] = 1,
            ["name"] = "P",
            ["workflows"] = new JsonArray(new JsonObject
            {
                ["id"] = "main",
                ["name"] = "Main",
                ["widgets"] = new JsonArray(new JsonObject
                {
                    ["id"] = id,
                    ["type"] = "test.widget",
                    ["version"] = 1,
                    ["position"] = new JsonObject { ["x"] = 0, ["y"] = 0 },
                    ["inputs"] = new JsonObject { [port] = new JsonObject() },
                }),
                ["links"] = new JsonArray(new JsonObject { ["from"] = from, ["to"] = id + ".input" }),
            }),
        };

        var checkedPath = definition switch { "id" => ".id", "portId" => ".inputs.", _ => ".from" };
        return !ProjectSerializer.Read(json.ToJsonString()).Issues.Any(issue => issue.Path?.Contains(checkedPath, StringComparison.Ordinal) == true);
    }

    private static JsonObject Properties(string level) =>
        (JsonObject)(level == "#" ? Schema["properties"] : Schema["$defs"]![level]!["properties"])!;

    // From this source file, so the test also runs from a build outside the repository, and else from the output
    // folder: a CI build (ContinuousIntegrationBuild) maps source paths to /_/, which isn't on disk.
    private static string SchemaPath([CallerFilePath] string source = "")
    {
        foreach (var start in new[] { Path.GetDirectoryName(source), AppContext.BaseDirectory })
        {
            for (var directory = string.IsNullOrEmpty(start) ? null : new DirectoryInfo(start); directory is not null; directory = directory.Parent)
            {
                var path = Path.Join(directory.FullName, "docs", "schema", "flowchemy-project.schema.json");
                if (File.Exists(path))
                {
                    return path;
                }
            }
        }

        throw new InvalidOperationException("docs/schema/flowchemy-project.schema.json wasn't found above this test's source or output folder.");
    }
}
