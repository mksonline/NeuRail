using System.Text.Json;
using NeuRail.Core.Data;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Serialization;
using NeuRail.Core.Tests.SampleWidgets;
using NeuRail.Core.Widgets;

namespace NeuRail.Core.Tests.Descriptors;

public sealed class WidgetDescriptorTests
{
    [Fact]
    public void Create_TextSource_PrintsTheDescriptorAsJson()
    {
        var json = JsonSerializer.Serialize(WidgetDescriptor.Create<TextSourceWidget>(), NeuRailJsonContext.Default.WidgetDescriptor);

        TestContext.Current.TestOutputHelper?.WriteLine(json);
        var expected = """
            {
              "typeId": "test.text-source",
              "name": "Text Source",
              "category": "Inputs",
              "icon": "TextFields",
              "description": "Provides a fixed piece of text.",
              "version": 1,
              "keywords": [],
              "audience": "everyone",
              "categoryOrder": 4,
              "inputs": [],
              "outputs": [
                {
                  "id": "text",
                  "label": "Text",
                  "dataType": "text",
                  "required": false,
                  "multiple": false
                }
              ],
              "properties": [
                {
                  "id": "value",
                  "label": "Text",
                  "editor": "multiline-text",
                  "valueType": "string",
                  "required": true,
                  "group": "basic",
                  "default": "World"
                }
              ],
              "oneOf": [],
              "requirements": []
            }
            """;
        Assert.Equal(expected.ReplaceLineEndings("\n"), json.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void Create_KeywordsAndAudience_ComeFromTheAttribute()
    {
        var descriptor = WidgetDescriptor.Create<FindableWidget>();

        // R4.18, R4.20: keywords are split and trimmed, each once; a category Core doesn't list comes after the built-in ones.
        Assert.Equal(["excel", "xlsx", "sql server"], descriptor.Keywords);
        Assert.Equal(WidgetAudience.Expert, descriptor.Audience);
        Assert.Equal(WidgetCategories.Ordered.Count, descriptor.CategoryOrder);
    }

    [Fact]
    public void Create_KeywordsAndAudience_RoundTripAsJson()
    {
        var descriptor = WidgetDescriptor.Create<FindableWidget>();

        var json = JsonSerializer.Serialize(descriptor, NeuRailJsonContext.Default.WidgetDescriptor);
        var read = JsonSerializer.Deserialize(json, NeuRailJsonContext.Default.WidgetDescriptor)!;

        Assert.Contains("\"audience\": \"expert\"", json, StringComparison.Ordinal);
        Assert.Equal(descriptor.Keywords, read.Keywords);
        Assert.Equal(WidgetAudience.Expert, read.Audience);
        Assert.Equal(descriptor.CategoryOrder, read.CategoryOrder);
    }

    [Fact]
    public void Deserialize_DescriptorWithoutTheNewFields_ReadsDefaults()
    {
        // A descriptor from a server before R4.18 has no keywords, audience or order.
        var read = JsonSerializer.Deserialize(
            """{"typeId":"a.b","name":"B","category":"Inputs","version":1,"inputs":[],"outputs":[],"properties":[]}""",
            NeuRailJsonContext.Default.WidgetDescriptor)!;

        Assert.Empty(read.Keywords);
        Assert.Equal(WidgetAudience.Everyone, read.Audience);
    }

    [Theory]
    [InlineData("Gather", 0, "Bring in what you know")]
    [InlineData("gather", 0, "Bring in what you know")]
    [InlineData("Think", 1, "Put AI to work")]
    [InlineData("Shape", 2, "Turn it into what you need")]
    [InlineData("Steer", 3, "Decide, repeat and reach out")]
    [InlineData("My Package", 4, null)]
    [InlineData(null, 4, null)]
    public void OrderOf_Category_FollowsTheOrderAFlowIsBuilt(string? category, int expected, string? hint)
    {
        Assert.Equal((expected, hint), (WidgetCategories.OrderOf(category), WidgetCategories.HintOf(category)));
    }

    [Fact]
    public void Create_ReferenceFields_MarksTheServerFieldAndTheStoreAndExpressionEditors()
    {
        var properties = WidgetDescriptor.Create<ReferenceFieldsWidget>().Properties.ToDictionary(property => property.Id);

        Assert.True(properties["authorization"].SendsToServer);
        Assert.Equal((Editors.Text, Editors.Store, Editors.Text, Editors.Expression), (properties["authorization"].Editor, properties["store"].Editor, properties["path"].Editor, properties["total"].Editor));
        Assert.All(properties.Values.Where(property => property.Id != "authorization"), property => Assert.False(property.SendsToServer));
        Assert.All(properties.Values, property => Assert.Equal("string", property.ValueType));
        var json = JsonSerializer.Serialize(properties["authorization"], NeuRailJsonContext.Default.Options);
        Assert.Contains("\"sendsToServer\": true", json, StringComparison.Ordinal);
        Assert.DoesNotContain("sendsToServer", JsonSerializer.Serialize(properties["store"], NeuRailJsonContext.Default.Options), StringComparison.Ordinal);
    }

    [Fact]
    public void Create_EverythingWidget_DescribesItsPorts()
    {
        var descriptor = WidgetDescriptor.Create<EverythingWidget>();

        Assert.Equal("test.everything", descriptor.TypeId);
        Assert.Equal("Everything", descriptor.Name);
        Assert.Equal("Testing", descriptor.Category);
        Assert.Null(descriptor.Icon);
        Assert.Null(descriptor.Description);
        Assert.Equal(2, descriptor.Version);
        Assert.Equal(new PortDescriptor("prompt", "Prompt", "text", true, false, "What to answer."), descriptor.Inputs[0]);
        Assert.Equal(new PortDescriptor("context", "Context", "documents", false, true, null), descriptor.Inputs[1]);
        Assert.Equal(new PortDescriptor("response", "Response", "text", false, false, null), Assert.Single(descriptor.Outputs));
    }

    [Fact]
    public void Create_EverythingWidget_DescribesItsProperties()
    {
        var properties = WidgetDescriptor.Create<EverythingWidget>().Properties.ToDictionary(property => property.Id);

        string[] ids = ["title", "count", "temperature", "enabled", "tone", "credential", "attachment", "variables", "limit"];
        Assert.Equal(ids, properties.Keys);
        Assert.Equal(Describe("text", "string", required: false, defaultJson: null), Summary(properties["title"]));
        Assert.Equal("e.g. Greeting", properties["title"].Placeholder);
        Assert.Equal("Shown above the result.", properties["title"].Description);
        Assert.Equal(Describe("number", "integer", required: false, defaultJson: "3"), Summary(properties["count"]));
        Assert.Equal(1d, properties["count"].Min);
        Assert.Equal(10d, properties["count"].Max);
        Assert.Equal(Describe("number", "number", required: false, defaultJson: "0.7"), Summary(properties["temperature"]));
        Assert.Equal(PropertyGroup.Advanced, properties["temperature"].Group);
        Assert.Equal(Describe("toggle", "boolean", required: false, defaultJson: "true"), Summary(properties["enabled"]));
        Assert.Equal(Describe("select", "enum", required: false, defaultJson: "\"veryFormal\""), Summary(properties["tone"]));
        string[] toneOptions = ["friendly", "veryFormal"];
        Assert.Equal(toneOptions, properties["tone"].Options!);
        Assert.Equal(Describe("credential", "credential", required: true, defaultJson: "\"Echo\""), Summary(properties["credential"]));
        Assert.Equal(Describe("file", "file", required: false, defaultJson: null), Summary(properties["attachment"]));
        Assert.Equal(Describe("key-value", "dictionary", required: false, defaultJson: "{}"), Summary(properties["variables"]));
        Assert.Equal(Describe("number", "integer", required: false, defaultJson: null), Summary(properties["limit"]));
        Assert.All(properties.Values.Where(property => property.Id != "temperature"), property => Assert.Equal(PropertyGroup.Basic, property.Group));
        Assert.All(properties.Values.Where(property => property.Id is not ("count" or "temperature")), property => Assert.Null(property.Min));
    }

    [Fact]
    public void Create_PortTypeWithoutDataType_Throws()
    {
        var exception = Assert.Throws<InvalidOperationException>(() => WidgetDescriptor.Create(typeof(NumberInputWidget<int>)));

        Assert.Contains("port Number carries Int32, which has no registered data type", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Create_CustomDataTypes_AreUsedForPorts()
    {
        var dataTypes = new DataTypeRegistry([BuiltInDataTypes.Text, new DataType("number", typeof(int), "Number")], []);

        var descriptor = WidgetDescriptor.Create(typeof(NumberInputWidget<int>), dataTypes);

        Assert.Equal("number", Assert.Single(descriptor.Inputs).DataType);
    }

    [Fact]
    public void Create_NullType_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => WidgetDescriptor.Create(null!));
    }

    private static string Describe(string editor, string valueType, bool required, string? defaultJson) =>
        $"{editor}|{valueType}|{required}|{defaultJson ?? "null"}";

    private static string Summary(PropertyDescriptor property) =>
        Describe(property.Editor, property.ValueType, property.Required, property.Default?.ToJsonString());

    // Generic, so assembly scans skip it: integers have no built-in data type.
    [Widget("test.number-input", "Number input", "Testing")]
    private sealed class NumberInputWidget<TUnused> : WidgetBase
    {
        [Input("Number")]
        public Input<int> Number { get; } = new();

        protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
