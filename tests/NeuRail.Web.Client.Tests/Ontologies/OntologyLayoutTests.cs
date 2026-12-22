using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Client.Tests.Ontologies;

/// <summary>The saved picture (M18.2): its JSON, what reading forgives and what the server refuses.</summary>
public sealed class OntologyLayoutTests
{
    [Fact]
    public void ReadWrite_RoundTrips()
    {
        var layout = OntologyLayout.Read("""{"collapsed":["hr-db"],"dismissed":["id|Employee|emp_id"],"version":1}""")
            .With("Ünïcode \"thing\".x", new ThingPlace(-24, 100.5, 7)).With("Employee", new ThingPlace(0, 48, 0));

        var written = layout.Write();
        var read = OntologyLayout.Read(written);

        Assert.True(OntologyLayout.TryValidate(written, out var problem), problem);
        Assert.Equal(written, read.Write());
        Assert.Equal(new ThingPlace(-24, 100.5, 7), read.Things["Ünïcode \"thing\".x"]);
        Assert.Equal(["hr-db"], read.Collapsed);
        Assert.Equal(["id|Employee|emp_id"], read.Dismissed);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("""{"things":[1,2]}""")]
    [InlineData("""{"things":{"A":{"x":"left"}}}""")]
    public void Read_BrokenOrForeignJson_IsEmpty(string? json) => Assert.Equal(OntologyLayout.Empty.Write(), OntologyLayout.Read(json).Write());

    [Fact]
    public void Read_APartItCantUse_IsDroppedAndTheRestKept()
    {
        var layout = OntologyLayout.Read("""{"things":{"A":{"x":1,"y":2,"colour":3},"B":{"x":1,"y":2,"colour":9},"C":null,"D":{"x":1e9,"y":0,"colour":0}},"collapsed":[null,"","s"],"later":true}""");

        Assert.Equal(["A"], layout.Things.Keys);
        Assert.Equal(["s"], layout.Collapsed);
    }

    public static TheoryData<string, string> Refused => new()
    {
        { $$$"""{"things":{{{{string.Join(",", Enumerable.Range(0, 501).Select(i => $"\"T{i}\":{{\"x\":0,\"y\":0,\"colour\":0}}"))}}}},"version":1}""", "more than 500" },
        { $$$"""{"things":{"{{{new string('a', 129)}}}":{"x":0,"y":0,"colour":0}},"version":1}""", "longer than 128" },
        { """{"things":{"A":{"x":0,"y":0,"colour":8}},"version":1}""", "colour" },
        { """{"things":{"A":{"x":100001,"y":0,"colour":0}},"version":1}""", "outside" },
        { $$"""{"dismissed":["{{new string('a', 65_536)}}"],"version":1}""", "larger than 64 KB" },
        { """{"things":{"A":{"x":0,"y":0,"colour":"red;background:url(//x)"}},"version":1}""", "shape" },
        { """{"things":{"A":{"x":"0","y":0,"colour":0}},"version":1}""", "shape" },
        { """{"things":{"A":{"x":0,"y":0,"colour":0,"style":"x"}},"version":1}""", "shape" },
        { """{"html":"<script>","version":1}""", "shape" },
        { """{"things":{"A":null},"version":1}""", "no place" },
        { """{"things":{}}""", "version" },
        { "", "JSON" },
    };

    [Theory]
    [MemberData(nameof(Refused))]
    public void TryValidate_TooManyThingsLongNameColourOutOfRangeOrTooLarge_SaysWhy(string json, string why)
    {
        Assert.False(OntologyLayout.TryValidate(json, out var problem));
        Assert.Contains(why, problem, StringComparison.Ordinal);
    }

    [Fact]
    public void Pruned_DropsThingsTheDocumentLacks()
    {
        var layout = OntologyLayout.Empty.With("Employee", new ThingPlace(0, 0, 0)).With("Gone", new ThingPlace(0, 0, 1));

        Assert.Equal(["Employee"], layout.Pruned(OntologySamples.Hr).Things.Keys);
    }

    [Fact]
    public void Renamed_MovesThePlace()
    {
        var place = new ThingPlace(24, 48, 2);
        var layout = OntologyLayout.Empty.With("Employee", place);

        Assert.Equal(place, Assert.Single(layout.Renamed("Employee", "Person").Things, pair => pair.Key == "Person").Value);
        Assert.Same(layout, layout.Renamed("Nobody", "Person"));
    }
}
