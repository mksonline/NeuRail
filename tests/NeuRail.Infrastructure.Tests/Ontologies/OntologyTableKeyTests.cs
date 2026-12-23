using NeuRail.Core.Ontology;
using NeuRail.Infrastructure.DocumentStores;
using NeuRail.Infrastructure.Ontologies;

namespace NeuRail.Infrastructure.Tests.Ontologies;

/// <summary>The one way a table is written for its sensitivity labels: whatever a read takes for one table has one key.</summary>
public sealed class OntologyTableKeyTests
{
    [Fact]
    public void Of_EveryPathThatOpensAFile_HasTheFilesKey()
    {
        // Every mix of what a read trims or turns around, before and after the path; those the reading code refuses are left out.
        string[] around = ["", " ", "/", "\\", "/ ", " /", "\\ /", "/ /", "\t", "\u00a0", "//"];
        var file = OntologyTableKey.Of("$store:Data", "hr/pay.csv");
        var opened = 0;
        foreach (var path in around.SelectMany(before => around.Select(after => $"{before}hr/pay.csv{after}")).SelectMany(path => new[] { path, path.Replace("hr/", "hr\\", StringComparison.Ordinal) }))
        {
            var (_, located) = StoreFileReader.Locate("$store:Data", path, ["", " ", ".csv", ".csv "], "a file");
            if (!StorePaths.TryNormalize(located, out var normalized, out _))
            {
                continue;
            }

            opened++;
            Assert.Equal("hr/pay.csv", normalized);
            Assert.Equal(file, OntologyTableKey.Of("$store:Data", path));
        }

        Assert.True(opened > 100, $"Only {opened} spellings open the file.");
    }

    [Theory]
    [InlineData("$store:Data", "a.csv", "$store:Data", "b.csv", false)]
    [InlineData("$store:Data", "jan.2026.csv", "$store:Data", "feb.2026.csv", false)]
    [InlineData("$store:Data", "a.csv", "Data", "a.csv", false)]
    [InlineData("$store:Data", "b.xlsx#One", "$store:Data", "b.xlsx#Two", false)]
    [InlineData("$store:Data", "b.xlsx#One", "$store:Data", "b.xlsx", true)]
    [InlineData("$store:Data", "b.xlsx# ", "$store:Data", "b.xlsx#Two", true)]
    [InlineData("$store:Data", "b.xlsx# ", "$store:Data", "c.xlsx#Two", false)]
    [InlineData("shop", "dbo.[Pay]", "Shop", "pay", true)]
    [InlineData("shop", "pay", "shop", "staff", false)]
    public void MayBe_TwoTables_AreOneUnlessTheySurelyDiffer(string source, string table, string otherSource, string otherTable, bool same)
    {
        var (one, other) = (OntologyTableKey.Of(source, table), OntologyTableKey.Of(otherSource, otherTable));

        Assert.Equal(same, one.MayBe(other));
        Assert.Equal(same, other.MayBe(one));
        Assert.Equal(same, OntologyTableKey.Finder([other, other])(one).Count() == 1);
    }

    [Fact]
    public void Of_AnyCharacter_IsNoErrorAndCaseNeverMatters()
    {
        // Every UTF-16 unit, lone surrogates and U+FFFE included, alone and before a combining mark: a read finds a sheet
        // ignoring case, so names that are equal so must have one key.
        var differ = new List<string>();
        foreach (var mark in new[] { "", "\u0308", "\u0331", "\u030a", "\u030c", "\u0345" })
        {
            var first = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var unit = 0; unit <= char.MaxValue; unit++)
            {
                var name = $"x{(char)unit}{mark}x";
                if (!first.TryAdd(name, name) && OntologyTableKey.Of("$store:Data", $"b.xlsx#{name}") != OntologyTableKey.Of("$store:Data", $"b.xlsx#{first[name]}"))
                {
                    differ.Add($"{unit:X4}+{mark}");
                }

                _ = OntologyTableKey.Of("$store:Data", $"{name}.csv");
            }
        }

        Assert.Empty(differ);
    }

    [Fact]
    public void Of_AThingWithNoHome_IsNull() => Assert.Null(OntologyTableKey.Of(new OntologyDocument { Classes = OntologyMap.Of(("Idea", new OntologyClass())) }, "Idea"));
}
