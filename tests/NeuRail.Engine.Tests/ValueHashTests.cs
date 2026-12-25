using System.Globalization;
using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.Widgets;

namespace NeuRail.Engine.Tests;

/// <summary>What the step cache's key sees of an input value (R6.5): its content, or nothing, and then the step isn't reused.</summary>
public sealed class ValueHashTests
{
    private static Table Table(object? cell = null, string column = "amount", string name = "Invoices", bool truncated = false) =>
        new(name, [new(column, ColumnType.Number)], [[cell]]) { Truncated = truncated };

    [Fact]
    public void Of_EqualContent_IsEqual()
    {
        Assert.Equal(ValueHash.Of(Table(1m)), ValueHash.Of(Table(1m)));
        Assert.Equal(ValueHash.Of(Ontology("Person")), ValueHash.Of(Ontology("Person")));
        Assert.Equal(ValueHash.Of(new List<string> { "a", "b" }), ValueHash.Of(new[] { "a", "b" }));
    }

    [Fact]
    public void Of_DifferentContent_Differs()
    {
        var line = new Citation(1, "Docs", "a.md", null, "Acme 10");
        object?[] values =
        [
            null, "", "1", 1m, 1, true, false, Array.Empty<string>(), new[] { "ab" }, new[] { "a", "b" }, new[] { new[] { "a" }, ["b"] }, new byte[] { 1 }, new byte[] { 2 },
            new DateTimeOffset(2026, 12, 23, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 12, 23, 0, 0, 0, TimeSpan.Zero).AddTicks(1),
            Table(), Table(1m), Table(1m, column: "total"), Table(1m, name: "Orders"), Table(1m, truncated: true),
            Ontology("Person"), Ontology("Employee"), Ontology("Person", confirmed: false),
            new TableSource("Shop", "Orders"), new TableSource("Shop", "Orders", "Sales"), new TableSource("Shop", "Orders") { Floor = Sensitivity.Confidential },
            new TableSource("Shop") { Query = new QueryText("SELECT 1") }, new TableSource("Shop") { Query = new QueryText("SELECT 2") },
            new TableSource("Shop") { Query = new QueryText("SELECT 1") { Parameters = new Dictionary<string, object?> { ["p1"] = "a" } } },
            new TableSource("Shop") { Query = new QueryText("SELECT 1") { Parameters = new Dictionary<string, object?> { ["p1"] = "b" } } },
            new Answer("Acme", [line]), new Answer("Acme", [line with { Passage = "Acme 11" }]), ("a", 1), ("a", 2),
        ];

        Assert.Equal(values.Length, values.Select(ValueHash.Of).Distinct().Count());
        Assert.DoesNotContain(null, values.Select(ValueHash.Of));
    }

    [Fact]
    public void Of_AnotherCulture_IsTheSame()
    {
        var before = ValueHash.Of(1.5);
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            Assert.Equal(before, ValueHash.Of(1.5));
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Fact]
    public void Of_ContentItCantSee_IsNull()
    {
        var loop = new Loop();
        loop.Next = loop;
        using var stream = new MemoryStream([1]);

        Assert.All([new object(), stream, (Func<int>)(() => 1), typeof(string), loop, new Throws(), new[] { new object() }, new Holds(new object())], value => Assert.Null(ValueHash.Of(value)));
    }

    private static OntologyDocument Ontology(string thing, bool confirmed = true) => new()
    {
        Name = "Hr",
        Classes = OntologyMap.Of((thing, new OntologyClass { Annotations = OntologyMap.Of((OntologyAnnotations.Status, OntologyValue.Of(confirmed ? "confirmed" : "draft"))) })),
    };

    private sealed class Loop
    {
        public Loop? Next { get; set; }
    }

    private sealed class Throws
    {
        public string Value => throw new InvalidOperationException();
    }

    private sealed record Holds(object Value);
}
