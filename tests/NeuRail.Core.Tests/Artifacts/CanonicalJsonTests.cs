using System.Text.Json.Nodes;
using NeuRail.Core.Artifacts;

namespace NeuRail.Core.Tests.Artifacts;

/// <summary>Canonical JSON (DEC-092): the same value always writes the same bytes, so keys hash the same everywhere.</summary>
public sealed class CanonicalJsonTests
{
    [Fact]
    public void Write_Object_SortsKeysAndDropsWhitespace()
    {
        var written = CanonicalJson.Write(JsonNode.Parse("""{ "b": [1, 2], "a": { "z": true, "y": null } }"""));

        Assert.Equal("""{"a":{"y":null,"z":true},"b":[1,2]}""", written);
    }

    [Theory]
    [InlineData("1.0", "1")]
    [InlineData("-0", "0")]
    [InlineData("1e2", "100")]
    [InlineData("0.5", "0.5")]
    [InlineData("1E-7", "1e-7")]
    [InlineData("1e21", "1e21")]
    [InlineData("123456789012", "123456789012")]
    public void Write_Number_IsNormalized(string number, string expected) =>
        Assert.Equal(expected, CanonicalJson.Write(JsonNode.Parse(number)));

    [Fact]
    public void Write_String_EscapesOnlyWhatJsonNeeds()
    {
        var written = CanonicalJson.Write(JsonValue.Create("é \"quoted\" \\ \n\u0001 <b>"));

        Assert.Equal("\"é \\\"quoted\\\" \\\\ \\n\\u0001 <b>\"", written);
    }

    [Fact]
    public void Write_Date_WritesItAsItsString()
    {
        var written = CanonicalJson.Write(new JsonObject { ["at"] = JsonValue.Create(new DateOnly(2026, 12, 19)) });

        Assert.Equal("""{"at":"2026-12-19"}""", written);
    }

    [Fact]
    public void Hash_SameValueWrittenDifferently_IsEqual()
    {
        var one = CanonicalJson.Hash(JsonNode.Parse("""{"a":1.0,"b":"x"}"""));
        var two = CanonicalJson.Hash(JsonNode.Parse("""{ "b" : "x", "a" : 1 }"""));

        Assert.Equal(one, two);
        Assert.True(ArtifactHash.IsHash(one));
    }

    [Fact]
    public void Write_TooDeep_Throws()
    {
        JsonNode node = new JsonArray();
        for (var i = 0; i < CanonicalJson.MaxDepth + 1; i++)
        {
            node = new JsonArray(node);
        }

        Assert.Throws<ArgumentException>(() => CanonicalJson.Write(node));
    }

    [Fact]
    public void Write_Null_IsNull() => Assert.Equal("null", CanonicalJson.Write(null));

    [Fact]
    public void Write_EveryEscape_IsTheShortForm()
    {
        var written = CanonicalJson.Write(JsonValue.Create("\b\f\r\t\u001f"));

        Assert.Equal("\"\\b\\f\\r\\t\\u001f\"", written);
    }

    [Fact]
    public void Write_ValuesOfEveryKind_AreWritten()
    {
        var node = JsonNode.Parse("""{"t":true,"f":false,"n":null,"a":[],"o":{},"s":"x","d":-2.5e-3}""");

        Assert.Equal("""{"a":[],"d":-0.0025,"f":false,"n":null,"o":{},"s":"x","t":true}""", CanonicalJson.Write(node));
    }

    [Fact]
    public void Write_ValueFromAnElement_IsWrittenLikeTheSame()
    {
        using var document = System.Text.Json.JsonDocument.Parse("""{"s":"x","n":1.50}""");
        var fromElement = JsonObject.Create(document.RootElement.Clone());

        Assert.Equal("""{"n":1.5,"s":"x"}""", CanonicalJson.Write(fromElement));
    }

    [Fact]
    public void Write_LargeAndSmallNumbers_UseTheShortestExponent()
    {
        Assert.Equal("1.5e300", CanonicalJson.Write(JsonNode.Parse("1.5e300")));
        Assert.Equal("-1.5e-300", CanonicalJson.Write(JsonNode.Parse("-1.5e-300")));
    }
}
