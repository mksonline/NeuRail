using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Data;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Tests.SampleWidgets;
using NeuRail.Core.Widgets;

namespace NeuRail.Core.Tests.Widgets;

/// <summary>The query property type (C4, DEC-075): plain text in the file, parameters beside it at run time.</summary>
public sealed class QueryTextTests
{
    [Fact]
    public void Descriptor_QueryProperty_HasTheQueryTypeAndEditor()
    {
        var property = WidgetDescriptor.Create(typeof(QueryHolder)).Properties.Single(p => p.Id == "query");

        Assert.Equal((QueryText.ValueType, Editors.Query), (property.ValueType, property.Editor));
    }

    [Fact]
    public void Capture_Query_IsPlainText()
    {
        var widget = new QueryHolder { Query = new QueryText("SELECT a\nFROM t WHERE b = {{item}}") };

        var json = WidgetPropertyBinder.Capture(widget);

        Assert.Equal(JsonValueKind.String, json["query"]!.GetValueKind());
        Assert.Equal("SELECT a\nFROM t WHERE b = {{item}}", json["query"]!.GetValue<string>());
    }

    [Fact]
    public void Bind_Capture_RoundTripsTheQuery()
    {
        var widget = new QueryHolder();

        var issues = WidgetPropertyBinder.Bind(widget, new JsonObject { ["query"] = "SELECT a FROM t" });

        Assert.Empty(issues);
        Assert.Equal(new QueryText("SELECT a FROM t"), widget.Query);
        Assert.Equal("SELECT a FROM t", WidgetPropertyBinder.Capture(widget)["query"]!.GetValue<string>());
    }

    [Fact]
    public void Capture_EmptyQuery_IsLeftOut() =>
        Assert.False(WidgetPropertyBinder.Capture(new QueryHolder { Query = new QueryText("  ") }).ContainsKey("query"));

    [Fact]
    public void Bind_QueryNotText_IsAnIssue() =>
        Assert.NotEmpty(WidgetPropertyBinder.Bind(new QueryHolder(), new JsonObject { ["query"] = 42 }));

    [Fact]
    public void SetQueryParameters_KeepsTheTextAndAddsTheValues()
    {
        var widget = new QueryHolder { Query = new QueryText("SELECT a FROM t WHERE b = @p1") };

        WidgetPropertyBinder.SetQueryParameters(widget, "query", new Dictionary<string, object?> { ["p1"] = "x' OR 1=1 --" });

        Assert.Equal("SELECT a FROM t WHERE b = @p1", widget.Query!.Text);
        Assert.Equal("x' OR 1=1 --", widget.Query.Parameters["p1"]);
    }

    [Fact]
    public void SetQueryParameters_NotAQueryProperty_Throws() =>
        Assert.Throws<ArgumentException>(() => WidgetPropertyBinder.SetQueryParameters(new QueryHolder(), "note", new Dictionary<string, object?>()));

    [Fact]
    public void QueryText_Defaults_HaveNoParameters()
    {
        var query = new QueryText(" ");

        Assert.True(query.IsEmpty);
        Assert.Empty(query.Parameters);
        Assert.Equal(" ", query.ToString());
    }

    [Theory]
    [InlineData(Sensitivity.Public, "\"public\"")]
    [InlineData(Sensitivity.Internal, "\"internal\"")]
    [InlineData(Sensitivity.Confidential, "\"confidential\"")]
    public void Sensitivity_Json_IsTheLowercaseName(Sensitivity sensitivity, string json)
    {
        Assert.Equal(json, JsonSerializer.Serialize(sensitivity));
        Assert.Equal(sensitivity, JsonSerializer.Deserialize<Sensitivity>(json));
    }

    [Fact]
    public void TableColumn_Sensitivity_IsUnsetByDefault() =>
        Assert.Null(new TableColumn("amount", ColumnType.Number).Sensitivity);
}
