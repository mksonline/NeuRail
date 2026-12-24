using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.Services;
using NeuRail.Infrastructure.Descriptions;
using NeuRail.Infrastructure.Ontologies;
using NeuRail.Infrastructure.Tables;
using NeuRail.Web.Api;
using NeuRail.Web.Client.Ontologies;

namespace NeuRail.Web.Tests.Api;

/// <summary>What a save lowers (M11.2d): each column's label, by the table it is in.</summary>
public sealed class OntologyLabelsTests
{
    /// <summary>R6.11: a run, a save, Check on data and the browser give a column one label, however its table is written.</summary>
    [Fact]
    public async Task RunSaveCheckAndBrowser_GiveOneLabel()
    {
        // Each second thing marks a column of the first one's table, written its own way.
        (string Thing, string Source, string Table, string Detail, string Column, string? Label, bool Hidden)[] details =
        [
            ("Pay", "$store:Data", "hr/pay.csv", "remark", "note", null, true),
            ("Slip", "$store:Data", "/HR\\pay.csv", "memo", "Note", "confidential", true),
            ("Jan", "$store:Data", "b.xlsx#Jan", "total", "sum", null, true),
            ("Any", "$store:Data", "b.xlsx", "whole", "SUM", "confidential", true),
            ("Feb", "$store:Data", "b.xlsx#Feb", "count_feb", "count", null, false),
            ("Staff", "db", "hr.staff", "grade", "band", null, true),
            ("Seller", "DB", "[sales].[staff]", "rank", "band", "confidential", true),
            ("Order", "db", "orders", "phone", "phone", null, true),
            ("Parcel", "db", "parcels", "tel_no", "phone", "internal", false),
        ];
        var document = new OntologyDocument
        {
            Name = "All",
            Classes = OntologyMap.Of([.. details.Select(each => (each.Thing, new OntologyClass
            {
                Slots = [each.Detail],
                Annotations = OntologyMap.Of((OntologyAnnotations.Source, OntologyValue.Of(each.Source)), (OntologyAnnotations.Table, OntologyValue.Of(each.Table))),
            }))]),
            Slots = OntologyMap.Of([.. details.Select(each =>
                (each.Detail, new OntologySlot().WithAnnotation(OntologyAnnotations.Column, each.Column).WithAnnotation(OntologyAnnotations.Sensitivity, each.Label)))]),
        };
        var checker = new OntologySampleChecker(new OneRow(query => details.First(each => query.Table == each.Table || $"{query.Path}{(query.Sheet is { } sheet ? "#" + sheet : string.Empty)}" == each.Table).Column));
        var masked = QuestionPreview.Of(document, string.Empty).Masked;

        foreach (var each in details)
        {
            var read = new Table(each.Thing, [new(each.Column, ColumnType.Text)], [["x"]]);
            var run = TableLabels.Apply(new DataTableQuery(), new TableRead(read, each.Source, each.Table, null, document), SharedTags.None).Columns[0].Sensitivity;
            var save = OntologyLabels.SavedLabels(document, document, each.Thing)[each.Detail];
            // Peek doesn't read a workbook whose sheet isn't named, so there is nothing to compare.
            var check = each.Table == "b.xlsx" ? run : (await checker.PeekAsync(document, each.Thing, TestContext.Current.CancellationToken)).Rows[0][0].Sensitivity;

            Assert.Equal((each.Thing, each.Hidden, each.Hidden, each.Hidden, each.Hidden), (each.Thing, run == Sensitivity.Confidential, save == Sensitivity.Confidential, check == Sensitivity.Confidential, masked.Contains($"{each.Thing}.{each.Detail}")));
        }
    }

    private sealed class OneRow(Func<DataTableQuery, string> column) : IDataTableSource
    {
        public Task<Table> ReadAsync(DataTableQuery query, CancellationToken cancellationToken) =>
            Task.FromResult(new Table("t", [new(column(query), ColumnType.Text)], [["x"]]));
    }

    [Fact]
    public void Lowered_AFilesNameWithAReason_CountsForItsPlace()
    {
        var lowered = OntologyLabels.Lowered(Files("name: confidential", "link"), Files("name: lowered", "link"));

        // One reason for one name: the place only spelled it.
        Assert.NotEmpty(lowered);
        Assert.All(lowered, each => Assert.Equal("test data", each.Why));
    }

    [Fact]
    public void Lowered_AFilesHiddenNameRemoved_ItsPlaceNeedsAReason()
    {
        var before = Files("name: confidential");
        var gone = Files();
        var removed = OntologyLabels.Removed([], before, gone).ToList();
        string? noReason = null;

        // In one save, and in two: the place comes back when the name is long gone.
        Assert.Equal(["Passport.link confidential → internal"], OntologyLabels.Lowered(Files("name: confidential", "link"), Files("link")).Select(each => each.Change));
        Assert.Contains(("Passport.link confidential → internal", noReason), OntologyLabels.Lowered(gone, Files("link"), removed));
        Assert.Contains(("Passport.file confidential → internal", noReason), OntologyLabels.Lowered(gone, Files("file"), removed));
    }

    private static OntologyDocument Files(params string[] details) => new()
    {
        Name = "Files",
        Classes = OntologyMap.Of(("Passport", new OntologyClass
        {
            Slots = [.. details.Select(each => each.Split(':')[0])],
            Annotations = OntologyMap.Of((OntologyAnnotations.Source, OntologyValue.Of("$store:HR")), (OntologyAnnotations.Table, OntologyValue.Of("passports/"))),
        })),
        Slots = OntologyMap.Of([.. details.Select(each => (each.Split(':')[0], each.EndsWith("confidential", StringComparison.Ordinal) ? new OntologySlot().WithAnnotation(OntologyAnnotations.Sensitivity, "confidential")
            : each.EndsWith("lowered", StringComparison.Ordinal) ? OntologySerializer.Read("slots:\n  name: { annotations: { neurail.sensitivity: internal, neurail.sensitivity_override: { from: confidential, reason: test data } } }", OntologyFormat.Yaml).Document!.Slots["name"]
            : new OntologySlot()))]),
    };

    [Theory]
    [InlineData("$store:Data", "jan.csv", "feb.csv")]
    [InlineData("$store:Data", "jan.xlsx#Orders", "feb.xlsx#Orders")]
    [InlineData("shop", "dbo.jan", "dbo.feb")]
    public void Lowered_TablesWhoseNamesEndAlike_AreToldApart(string source, string first, string second)
    {
        var lowered = OntologyLabels.Lowered(Document("confidential"), Document("internal"));

        Assert.Equal("Jan.jan_notes confidential → internal", Assert.Single(lowered).Change);

        OntologyDocument Document(string january) => new()
        {
            Classes = OntologyMap.Of(("Jan", Thing(first, "jan_notes")), ("Feb", Thing(second, "feb_notes"))),
            Slots = OntologyMap.Of(("jan_notes", Notes(january)), ("feb_notes", Notes("confidential"))),
        };

        OntologyClass Thing(string table, string detail) => new()
        {
            Slots = [detail],
            Annotations = OntologyMap.Of((OntologyAnnotations.Source, OntologyValue.Of(source)), (OntologyAnnotations.Table, OntologyValue.Of(table))),
        };

        static OntologySlot Notes(string label) => new()
        {
            Annotations = OntologyMap.Of((OntologyAnnotations.Column, OntologyValue.Of("notes")), (OntologyAnnotations.Sensitivity, OntologyValue.Of(label))),
        };
    }

    // Ways to write one file or sheet that a read takes for the same one. A blank sheet reads the workbook's first, which
    // may be any of them.
    public static TheoryData<string, string, string, string> Respelled => new()
    {
        { "$store:Data", "hr/pay.csv", "$store:Data", "/hr/pay.csv" },
        { "$store:Data", "hr/pay.csv", "$store:Data", "hr\\pay.csv" },
        { "$store:Data", "hr/pay.csv", "$store:Data", " / hr/pay.csv / " },
        { "$store:Data", "hr/pay.csv", "$store:Data", "HR/Pay.CSV" },
        { "$store:Data", "hr/pay.csv", "$STORE:data", "hr/pay.csv" },
        { "$store:Data", "hr/pay.csv", "the $store:Data store", "hr/pay.csv" },
        { "$store:Data", "caf\u00e9.csv", "$store:Data", "cafe\u0301.csv" },
        { "$store:Data", "book.xlsx#T\u0308eam", "$store:Data", "book.xlsx#t\u0308eam" },
        { "$store:Data", "book.xlsx#Pay", "$store:Data", "/book.xlsx#Pay" },
        { "$store:Data", "book.xlsx#Pay", "$store:Data", "book.xlsx# pay " },
        { "$store:Data", "book.xlsx#Pay", "$store:Data", "book.xlsx# " },
        { "$store:Data", "book.xlsx#Pay", "$store:Data", "book.xlsx " },
        { "$store:Data", "book.xlsx# ", "$store:Data", "book.xlsx#Pay" },
        { "shop", "dbo.pay", "SHOP", " pay " },
    };

    [Theory]
    [MemberData(nameof(Respelled))]
    public void Lowered_TheSameFileWrittenAnotherWay_IsStillALowering(string source, string table, string otherSource, string otherTable)
    {
        var lowered = OntologyLabels.Lowered(One("Pay", source, table, "confidential"), One("Wages", otherSource, otherTable, "internal"));

        Assert.Equal("Wages.wages_notes confidential → internal", Assert.Single(lowered).Change);
    }

    [Theory]
    [MemberData(nameof(Respelled))]
    public void SavedLabels_TheSameFileWrittenAnotherWay_KeepsItsLabel(string source, string table, string otherSource, string otherTable)
    {
        var labels = OntologyLabels.SavedLabels(One("Pay", source, table, "confidential"), One("Wages", otherSource, otherTable, "public"), "Wages");

        Assert.Equal(Sensitivity.Confidential, labels["wages_notes"]);
    }

    [Theory]
    [InlineData("$store:Data", "book.xlsx#Pay", "$store:Data", "book.xlsx#Teams")]
    [InlineData("$store:Data", "book.xlsx#Pay", "$store:Data", "other.xlsx# ")]
    [InlineData("$store:Data", "hr/pay.csv", "$store:Data", "pay.csv")]
    [InlineData("$store:Data", "pay.csv", "$store:Other", "pay.csv")]
    public void SavedLabels_AnotherFileOrSheet_HasNone(string source, string table, string otherSource, string otherTable) =>
        Assert.Empty(OntologyLabels.SavedLabels(One("Pay", source, table, "confidential"), One("Wages", otherSource, otherTable, "public"), "Wages"));

    [Fact]
    public void Lowered_ASheetLeftBlankBesideAConfidentialOne_IsntALoweringUntilSomethingChanges()
    {
        var saved = One("Pay", "$store:Data", "book.xlsx#Pay", "confidential");
        var first = One("First", "$store:Data", "book.xlsx# ", "internal");
        var both = Both(saved, first);

        Assert.Empty(OntologyLabels.Lowered(both, both));
    }

    [Theory]
    [InlineData("$store:Data", "book.xlsx#Pay", "book.xlsx")]
    [InlineData("$store:Data", "hr/pay.csv", "hr/pay.csv")]
    [InlineData("shop", "dbo.pay", "pay")]
    public void Lowered_BesideAThingWithNoTableNamedLikeIt_IsStillALowering(string source, string table, string decoy)
    {
        // Nothing reads the decoy, so its Confidential detail keeps no column of the real table labelled.
        var after = One("Pay", source, table, "internal");
        var beside = One("Decoy", source, table, "confidential");
        var nowhere = beside.Classes["Decoy"].WithAnnotation(OntologyAnnotations.Table, null);

        var lowered = OntologyLabels.Lowered(One("Pay", source, table, "confidential"), Both(after, beside with { Classes = OntologyMap.Of((decoy, nowhere)) }));

        Assert.Equal("Pay.pay_notes confidential → internal", Assert.Single(lowered).Change);
    }

    [Fact]
    public void Lowered_OneOfTwoThingsOnAFileMovesAway_IsFoundByItsName()
    {
        var pay = One("Pay", "$store:Data", "hr/pay.csv", "confidential");
        var saved = Both(pay, One("Wages", "$store:Data", "/hr/pay.csv", "confidential"));
        var sent = Both(pay, One("Wages", "$store:Data", "old/pay.csv", "public"));

        Assert.Equal("Wages.wages_notes confidential → public", Assert.Single(OntologyLabels.Lowered(saved, sent)).Change);
        Assert.Equal(Sensitivity.Confidential, OntologyLabels.SavedLabels(saved, sent, "Wages")["wages_notes"]);
    }

    [Fact]
    public void Lowered_TwoThingsMoveToOneFile_EachIsFoundByItsName()
    {
        var saved = Both(One("Pay", "$store:Data", "a.csv", "internal"), One("Wages", "$store:Data", "b.csv", "confidential"));
        var sent = Both(One("Pay", "$store:Data", "c.csv", "internal"), One("Wages", "$store:Data", "/c.csv", "internal"));

        Assert.Equal("Wages.wages_notes confidential → internal", Assert.Single(OntologyLabels.Lowered(saved, sent)).Change);
    }

    [Fact]
    public void Lowered_TwoDetailsWithOneFullName_KeepsTheStricterLabel()
    {
        // A name may hold a dot: detail b.c of A and detail c of A.b are both A.b.c.
        static OntologyDocument Document(string table, string label)
        {
            var (first, second) = (One("A", "$store:Data", table, label), One("A.b", "$store:Data", "t2.csv", "internal"));
            return new OntologyDocument
            {
                Classes = OntologyMap.Of(("A", first.Classes["A"] with { Slots = ["b.c"] }), ("A.b", second.Classes["A.b"] with { Slots = ["c"] })),
                Slots = OntologyMap.Of(("b.c", first.Slots["a_notes"]), ("c", second.Slots["a.b_notes"])),
            };
        }

        var lowered = OntologyLabels.Lowered(Document("t1.csv", "confidential"), Document("t3.csv", "internal"));

        // Nothing says which of the two it was, so both are said.
        Assert.Equal(["A.b.c confidential → internal", "A.b.c confidential → internal"], lowered.Select(each => each.Change));
    }

    [Fact]
    public void Lowered_ManyDetailsOnOneColumn_TakesNoLongerPerDetail()
    {
        // 200,000 details that read one column: once each is a moment, each against all the others is minutes.
        var names = Enumerable.Range(0, 1000).Select(number => $"d{number}").ToList();
        var pay = One("Pay", "$store:Data", "pay.csv", "internal");
        var things = Enumerable.Range(0, 200).Select(number => KeyValuePair.Create($"T{number}", pay.Classes["Pay"] with { Slots = [], IsA = "Base" }));
        var document = new OntologyDocument
        {
            Classes = new([KeyValuePair.Create("Base", new OntologyClass { Slots = names }), .. things]),
            Slots = new(names.Select(name => KeyValuePair.Create(name, pay.Slots["pay_notes"]))),
        };

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var lowered = OntologyLabels.Lowered(document, document);

        Assert.Empty(lowered);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), $"It took {watch.Elapsed.TotalSeconds:0} s.");
    }

    private static OntologyDocument Both(OntologyDocument first, OntologyDocument second) => first with
    {
        Classes = new([.. first.Classes, .. second.Classes]),
        Slots = new([.. first.Slots, .. second.Slots]),
    };

    private static OntologyDocument One(string thing, string source, string table, string label) => new()
    {
        Classes = OntologyMap.Of((thing, new OntologyClass
        {
            Slots = [$"{thing.ToLowerInvariant()}_notes"],
            Annotations = OntologyMap.Of((OntologyAnnotations.Source, OntologyValue.Of(source)), (OntologyAnnotations.Table, OntologyValue.Of(table))),
        })),
        Slots = OntologyMap.Of(($"{thing.ToLowerInvariant()}_notes", new OntologySlot
        {
            Annotations = OntologyMap.Of((OntologyAnnotations.Column, OntologyValue.Of("notes")), (OntologyAnnotations.Sensitivity, OntologyValue.Of(label))),
        })),
    };
}
