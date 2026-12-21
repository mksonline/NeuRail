using System.Text.Json.Nodes;
using NeuRail.Core.Tests.SampleWidgets;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.TestKit;

namespace NeuRail.Core.Tests.Widgets;

public sealed class WidgetPropertyBinderTests
{
    [Fact]
    public void Capture_Defaults_WritesNonEmptyValuesInDeclarationOrder()
    {
        var json = WidgetPropertyBinder.Capture(new EverythingWidget());

        Assert.Equal(
            """{"count":3,"temperature":0.7,"enabled":true,"tone":"veryFormal","credential":"Echo","variables":{}}""",
            json.ToJsonString());
    }

    [Fact]
    public void Bind_EveryKind_SetsTheValues()
    {
        var widget = new EverythingWidget();
        var properties = JsonNode.Parse("""
            { "title": "Hi", "count": 5, "temperature": 1.5, "enabled": false, "tone": "friendly",
              "credential": "Local Ollama", "attachment": { "id": "f1", "name": "a.md" },
              "variables": { "name": "World" }, "limit": 7 }
            """)!.AsObject();

        var issues = WidgetPropertyBinder.Bind(widget, properties);

        Assert.Empty(issues);
        Assert.Equal("Hi", widget.Title);
        Assert.Equal(5, widget.Count);
        Assert.Equal(1.5, widget.Temperature);
        Assert.False(widget.Enabled);
        Assert.Equal(Tone.Friendly, widget.Tone);
        Assert.Equal(new CredentialRef("Local Ollama"), widget.Credential);
        Assert.Equal(new FileRef("f1", "a.md"), widget.Attachment);
        Assert.Equal("World", widget.Variables["name"]);
        Assert.Equal(7, widget.Limit);
    }

    [Fact]
    public void Bind_ThenCapture_RoundTripsEveryKind()
    {
        WidgetAssert.RoundTrips<EverythingWidget>(w =>
        {
            w.Title = "Hi";
            w.Count = 9;
            w.Temperature = 0.25;
            w.Enabled = false;
            w.Tone = Tone.Friendly;
            w.Credential = new CredentialRef("Local Ollama");
            w.Attachment = new FileRef("f1", "a.md");
            w.Variables = new Dictionary<string, string> { ["a"] = "1", ["b"] = "2" };
            w.Limit = 4;
        });
        WidgetAssert.RoundTrips<LimitsWidget>(w => w.Headers = new Dictionary<string, string> { ["Accept"] = "text/plain" });
    }

    [Fact]
    public void Bind_NoProperties_ReportsNothing()
    {
        Assert.Empty(WidgetPropertyBinder.Bind(new EverythingWidget(), null));
    }

    [Fact]
    public void Bind_UnknownProperty_WarnsWithFch3002()
    {
        var issue = Assert.Single(WidgetPropertyBinder.Bind(new EverythingWidget(), new JsonObject { ["colour"] = "blue" }));

        Assert.Equal(IssueCodes.UnknownProperty, issue.Code);
        Assert.Equal(IssueSeverity.Warning, issue.Severity);
        Assert.Equal("colour", issue.Path);
        Assert.Equal("Remove it, or check its spelling.", issue.Recommendation);
    }

    [Fact]
    public void Bind_MisspeltProperty_SuggestsTheClosestOne()
    {
        var issue = Assert.Single(WidgetPropertyBinder.Bind(new EverythingWidget(), new JsonObject { ["temprature"] = 1 }));

        Assert.Equal(IssueCodes.UnknownProperty, issue.Code);
        Assert.Equal("Did you mean \"temperature\"? Otherwise remove it.", issue.Recommendation);
    }

    [Fact]
    public void Bind_NullValue_KeepsTheDefault()
    {
        var widget = new EverythingWidget();

        Assert.Empty(WidgetPropertyBinder.Bind(widget, new JsonObject { ["count"] = null }));
        Assert.Equal(3, widget.Count);
    }

    [Theory]
    [InlineData("title", "5")]
    [InlineData("count", "\"five\"")]
    [InlineData("count", "2.5")]
    [InlineData("count", "10000000000")]
    [InlineData("count", "{}")]
    [InlineData("temperature", "\"hot\"")]
    [InlineData("temperature", "{}")]
    [InlineData("temperature", "true")]
    [InlineData("enabled", "\"yes\"")]
    [InlineData("tone", "\"rude\"")]
    [InlineData("tone", "1")]
    [InlineData("credential", "5")]
    [InlineData("attachment", "\"a.md\"")]
    [InlineData("attachment", "{ \"id\": \"f1\" }")]
    [InlineData("variables", "{ \"n\": 1 }")]
    [InlineData("variables", "[]")]
    public void Bind_WrongType_ReportsFch3003AndKeepsTheDefault(string id, string json)
    {
        var widget = new EverythingWidget();
        var before = WidgetPropertyBinder.Capture(widget);

        var issue = Assert.Single(WidgetPropertyBinder.Bind(widget, new JsonObject { [id] = JsonNode.Parse(json) }));

        Assert.Equal(IssueCodes.InvalidPropertyValue, issue.Code);
        Assert.Equal(IssueSeverity.Error, issue.Severity);
        Assert.Equal(id, issue.Path);
        Assert.True(JsonNode.DeepEquals(before, WidgetPropertyBinder.Capture(widget)));
    }

    [Fact]
    public void Bind_NumbersCreatedInCode_ConvertBetweenNumberTypes()
    {
        var widget = new LimitsWidget();

        var issues = WidgetPropertyBinder.Bind(widget, new JsonObject { ["atLeastOne"] = 4L, ["atMostTen"] = 7, ["bigNumber"] = 12 });

        Assert.Empty(issues);
        Assert.Equal(4, widget.AtLeastOne);
        Assert.Equal(7, widget.AtMostTen);
        Assert.Equal(12, widget.BigNumber);
    }

    [Fact]
    public void Bind_LongCreatedInCodeForADouble_Converts()
    {
        var widget = new LimitsWidget();

        Assert.Empty(WidgetPropertyBinder.Bind(widget, new JsonObject { ["atMostTen"] = 9L }));
        Assert.Equal(9, widget.AtMostTen);
    }

    [Fact]
    public void Bind_DecimalCreatedInCode_ReportsFch3003()
    {
        var issue = Assert.Single(WidgetPropertyBinder.Bind(new EverythingWidget(), new JsonObject { ["temperature"] = 1.5m }));

        Assert.Equal(IssueCodes.InvalidPropertyValue, issue.Code);
    }

    [Fact]
    public void Bind_FractionCreatedInCodeForAnInteger_ReportsFch3003()
    {
        var issue = Assert.Single(WidgetPropertyBinder.Bind(new LimitsWidget(), new JsonObject { ["bigNumber"] = 1.5 }));

        Assert.Equal(IssueCodes.InvalidPropertyValue, issue.Code);
    }

    [Fact]
    public void Bind_EnumNameInAnotherCase_IsAccepted()
    {
        var widget = new EverythingWidget { Tone = Tone.Friendly };

        Assert.Empty(WidgetPropertyBinder.Bind(widget, new JsonObject { ["tone"] = "VERYFORMAL" }));
        Assert.Equal(Tone.VeryFormal, widget.Tone);
    }

    [Fact]
    public void Bind_DictionaryInterfaces_ReceiveDictionaries()
    {
        var widget = new LimitsWidget();

        var issues = WidgetPropertyBinder.Bind(widget, JsonNode.Parse("""{ "tags": { "a": "1" }, "headers": { "b": "2" } }""")!.AsObject());

        Assert.Empty(issues);
        Assert.Equal("1", widget.Tags["a"]);
        Assert.Equal("2", widget.Headers!["b"]);
    }

    [Fact]
    public void Capture_EmptyReferences_AreLeftOut()
    {
        var json = WidgetPropertyBinder.Capture(new EverythingWidget { Credential = default, Attachment = default });

        Assert.False(json.ContainsKey("credential"));
        Assert.False(json.ContainsKey("attachment"));
    }

    [Fact]
    public void BindAndCapture_NullWidget_Throw()
    {
        Assert.Throws<ArgumentNullException>(() => WidgetPropertyBinder.Bind(null!, null));
        Assert.Throws<ArgumentNullException>(() => WidgetPropertyBinder.Capture(null!));
    }
}
