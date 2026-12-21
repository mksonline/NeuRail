using System.Text.Json.Nodes;
using NeuRail.Core.Artifacts;

namespace NeuRail.Core.Tests.Artifacts;

/// <summary>Artifact keys (DEC-092): the same operation, version, parameters and inputs give the same key; any change gives another.</summary>
public sealed class ArtifactKeyTests
{
    private static readonly string File = ArtifactHash.OfText("contract");

    [Fact]
    public void Create_Same_IsEqual()
    {
        var one = ArtifactKey.Create("parse", 1, new JsonObject { ["parser"] = "md", ["file"] = "a.md" }, [File]);
        var two = ArtifactKey.Create("parse", 1, new JsonObject { ["file"] = "a.md", ["parser"] = "md" }, [File]);

        Assert.Equal(one, two);
        Assert.Equal("parse", one.Operation);
        Assert.True(ArtifactHash.IsHash(one.Value));
    }

    [Fact]
    public void Create_AnyPartChanged_IsAnotherKey()
    {
        var key = ArtifactKey.Create("parse", 1, new JsonObject { ["file"] = "a.md" }, [File]).Value;

        Assert.NotEqual(key, ArtifactKey.Create("parse", 2, new JsonObject { ["file"] = "a.md" }, [File]).Value);
        Assert.NotEqual(key, ArtifactKey.Create("extract", 1, new JsonObject { ["file"] = "a.md" }, [File]).Value);
        Assert.NotEqual(key, ArtifactKey.Create("parse", 1, new JsonObject { ["file"] = "b.md" }, [File]).Value);
        Assert.NotEqual(key, ArtifactKey.Create("parse", 1, new JsonObject { ["file"] = "a.md" }, [ArtifactHash.OfText("other")]).Value);
    }

    [Fact]
    public void Create_DoesNotKeepTheCallersParameters()
    {
        var parameters = new JsonObject { ["file"] = "a.md" };

        ArtifactKey.Create("parse", 1, parameters);

        Assert.Null(parameters.Parent);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Parse")]
    [InlineData("parse file")]
    [InlineData("an-operation-name-that-is-longer-than-forty")]
    public void Create_BadOperation_Throws(string operation) =>
        Assert.Throws<ArgumentException>(() => ArtifactKey.Create(operation, 1));

    [Fact]
    public void Create_VersionBelowOne_Throws() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => ArtifactKey.Create("parse", 0));

    [Fact]
    public void ToString_ShowsOperationAndShortHash()
    {
        var key = ArtifactKey.Create("parse", 1);

        Assert.Equal($"parse@{key.Value[..8]}", key.ToString());
    }

    [Theory]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef", true)]
    [InlineData("0123456789ABCDEF0123456789abcdef0123456789abcdef0123456789abcdef", false)]
    [InlineData("0123456789abcdeg0123456789abcdef0123456789abcdef0123456789abcdef", false)]
    [InlineData("0123", false)]
    [InlineData(null, false)]
    public void IsHash_Text_IsTrueOnlyForAFullLowercaseHash(string? text, bool expected) => Assert.Equal(expected, ArtifactHash.IsHash(text));

    [Fact]
    public void Short_ShortText_IsItself() => Assert.Equal("abc", ArtifactHash.Short("abc"));
}
