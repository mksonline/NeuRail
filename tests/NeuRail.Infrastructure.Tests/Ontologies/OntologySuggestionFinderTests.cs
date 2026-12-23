using System.Globalization;
using System.Text;
using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Infrastructure.Ontologies;

namespace NeuRail.Infrastructure.Tests.Ontologies;

/// <summary>
/// What Check on data suggests from values (R5.19): the ID, a thing hidden in a column, a link. Tables are built here, so
/// each test says exactly what the values look like.
/// </summary>
public sealed class OntologySuggestionFinderTests
{
    private const OntologySuggestionKind Id = OntologySuggestionKind.Identifier;
    private const OntologySuggestionKind Thing = OntologySuggestionKind.ThingFromColumn;
    private const OntologySuggestionKind Link = OntologySuggestionKind.Link;

    [Fact]
    public void Find_NoIdAndAColumnOfDistinctValues_SuggestsTheId()
    {
        var found = Find(Of("Person", 30, ("Code", i => $"c{i}"), ("Town", i => i == 4 ? null : $"t{i}")));

        Assert.Equal([new OntologySuggestion(Id, "Person", "Code", null, 30, 30, 0)], found);
        Assert.Equal("id:Person.Code", found[0].Key);
    }

    [Fact]
    public void Find_TwoCandidates_PrefersTheKeyLikeName()
    {
        Assert.Equal("Emp_No", Only(Id, Of("Person", 30, ("Badge", i => 500 + i), ("Emp_No", i => $"e{i}"))).Detail);
        Assert.Equal("Badge", Only(Id, Of("Person", 30, ("Nick", i => $"n{i}"), ("Badge", i => 500 + i))).Detail);
        Assert.Equal("Nick", Only(Id, Of("Person", 30, ("Nick", i => $"n{i}"), ("Alias", i => $"a{i}"))).Detail);
    }

    [Fact]
    public void Find_PricesAndMomentsThatNeverRepeat_AreNoId() =>
        Assert.Empty(Find(Of("Sale", 30, ("Price", i => 10.5m + i), ("At", i => new DateTimeOffset(2026, 1, 1 + (i % 28), i % 24, i, 0, TimeSpan.Zero)))));

    [Fact]
    public void Find_ThingWithAnId_SuggestsNone() =>
        Assert.Empty(Find([Of("Person", 30, ("Code", i => $"c{i}"), ("Badge", i => 500 + i))], "Badge: { identifier: true }"));

    [Fact]
    public void Find_TextColumnOfFewValues_SuggestsAThing()
    {
        var found = Only(Thing, Of("Person", 60, ("Title", i => i == 7 ? "  " : $"title {i % 6}")));

        Assert.Equal(new OntologySuggestion(Thing, "Person", "Title", null, 59, 6, 0), found);
        Assert.Equal("thing:Person.Title", found.Key);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(13)]
    [InlineData(51)]
    public void Find_TooManyValuesTooFewOrTooLargeAShare_SuggestsNone(int distinct)
    {
        var rows = distinct == 51 ? 600 : 60;

        Assert.Empty(Find(Of("Person", rows, ("Title", i => $"title {i % distinct}"))));
    }

    [Fact]
    public void Find_AListThatIsKnownAlready_SuggestsNoThing()
    {
        var people = Of("Person", 60, ("Title", i => $"title {i % 6}"), ("Level", i => i % 6));

        Assert.Single(Find(people));
        Assert.Empty(Find([people], "Title: { range: titles }", "enums: { titles: { permissible_values: { a: {}, b: {} } } }"));
        Assert.Empty(Find([people], extraClasses: "  Title_: { annotations: { neurail.source: db, neurail.table: Person, neurail.values_of: title } }\n"));
    }

    [Fact]
    public void Find_ValuesThatAreAnIdOfTheSameThing_SuggestALinkToItself()
    {
        var found = Find([Of("Person", 60, ("EmpID", i => 101 + i), ("MgrID", i => i == 0 ? null : 101 + (i % 9)))], "EmpID: { identifier: true }");

        Assert.Equal([new OntologySuggestion(Link, "Person", "MgrID", "Person", 59, 9, 59)], found);
        Assert.Equal("link:Person.MgrID>Person", found[0].Key);
    }

    [Fact]
    public void Find_ValuesThatAreAnIdOfAnotherThing_SuggestALink()
    {
        var customers = Of("Customer", 40, ("Code", i => $"C{i:00}"));
        var orders = Of("Order", 50, ("Number", i => 9_000 + i), ("Customer_Code", i => i == 0 ? "gone" : $"c{i % 40:00}"));

        var found = Find([orders, customers], "Number: { identifier: true }\n  Code: { identifier: true }");

        Assert.Equal([new OntologySuggestion(Link, "Order", "Customer_Code", "Customer", 50, 41, 49)], found);
    }

    [Fact]
    public void Find_MoreThanOneInTwentyWithoutATarget_IsNoLink()
    {
        var found = Find([Of("Person", 60, ("EmpID", i => 101 + i), ("MgrID", i => i % 15 == 0 ? 9_000 + i : 101 + (i % 9)))], "EmpID: { identifier: true }");

        Assert.Empty(found);
    }

    [Fact]
    public void Find_LinkAgainstASuggestedId_SaysItNeedsIt()
    {
        var found = Find(Of("Person", 60, ("EmpID", i => 101 + i), ("MgrID", i => 101 + (i % 9))));

        Assert.Equal([Id, Link], found.Select(each => each.Kind));
        Assert.Equal(("EmpID", "Person"), (found[1].NeedsIdentifier, found[1].Target));
    }

    [Fact]
    public void Find_SmallWholeNumbers_FewerThanThreeTargets_SuggestNone()
    {
        var customers = Of("Customer", 100, ("CustomerID", i => 1 + i));

        Assert.Empty(Find([Of("Order", 60, ("OrderID", i => 7_000 + i), ("ShopID", i => 1 + (i % 2))), customers], "OrderID: { identifier: true }\n  CustomerID: { identifier: true }"));
        Assert.Empty(Find([Of("Order", 60, ("OrderID", i => 7_000 + i), ("Quantity", i => 1 + (i % 5))), customers], "OrderID: { identifier: true }\n  CustomerID: { identifier: true }"));
        Assert.Single(Find([Of("Order", 60, ("OrderID", i => 7_000 + i), ("ShopID", i => 1 + (i % 5))), customers], "OrderID: { identifier: true }\n  CustomerID: { identifier: true }"));
    }

    [Fact]
    public void Find_TwoThingsItCouldPointTo_PrefersTheOneItsNameHolds()
    {
        var shops = Of("Shop", 40, ("Shop_Key", i => 200 + i));
        var towns = Of("Town", 40, ("Town_Key", i => 200 + i));
        var orders = Of("Order", 40, ("Order_Key", i => 9_000 + i), ("Town_Number", i => 200 + (i % 20)));

        var found = Find([shops, towns, orders], "Shop_Key: { identifier: true }\n  Town_Key: { identifier: true }\n  Order_Key: { identifier: true }");

        Assert.Equal("Town", Assert.Single(found, each => each.Detail == "Town_Number").Target);
    }

    [Fact]
    public void Find_FewerThanTwentyRows_SuggestsNothing()
    {
        var (found, tooFew) = OntologySuggestionFinder.Find(
            Document([Of("Person", 19, ("Code", i => $"c{i}"))]), Rows([Of("Person", 19, ("Code", i => $"c{i}"))]), new OntologySampleChecker.PersonalValues(), TestContext.Current.CancellationToken);

        Assert.Empty(found);
        Assert.Equal(["Person"], tooFew);
    }

    [Fact]
    public void Find_ConfidentialDetail_IsNeverSuggested()
    {
        var secret = "annotations: { neurail.sensitivity: confidential }";
        var people = Of("Person", 60, ("EmpID", i => 101 + i), ("MgrID", i => 101 + (i % 9)), ("Title", i => $"title {i % 6}"));

        Assert.Equal([Id, Link, Thing], Find(people).Select(each => each.Kind));
        Assert.Empty(Find([people], $"EmpID: {{ {secret} }}\n  Title: {{ {secret} }}"));
        Assert.DoesNotContain(Find([people], $"MgrID: {{ {secret} }}"), each => each.Detail == "MgrID");
        // By its name alone, by another detail that reads the same column, and by what its values look like.
        Assert.Empty(Find(Of("Person", 60, ("SSN", i => 101 + i), ("Salary", i => 101 + (i % 9)))));
        Assert.Empty(Find([Of("Person", 60, ("Title", i => $"title {i % 6}"))], $"Job: {{ annotations: {{ neurail.column: Title, neurail.sensitivity: confidential }} }}", moreDetails: ", Job"));
        Assert.Empty(Find(Of("Person", 60, ("Contact", i => $"person{i}@example.com"))));
    }

    [Fact]
    public void Find_MoreThanTwenty_KeepsTheBestTwentyAndFiveLinks()
    {
        var columns = new List<(string, Func<int, object?>)> { ("EmpID", i => 101 + i) };
        columns.AddRange(Enumerable.Range(0, 8).Select(n => ($"Boss{n}_ID", (Func<int, object?>)(i => 101 + ((i + n) % 9)))));
        columns.AddRange(Enumerable.Range(0, 30).Select(n => ($"List{n}", (Func<int, object?>)(i => $"v{i % (3 + (n % 5))}"))));

        var found = Find(Of("Person", 60, [.. columns]));

        Assert.Equal(20, found.Count);
        Assert.Equal((1, 5, 14), (found.Count(each => each.Kind == Id), found.Count(each => each.Kind == Link), found.Count(each => each.Kind == Thing)));
        Assert.Equal(20, found.Select(each => each.Key).Distinct().Count());
    }

    [Fact]
    public void Find_DetailAlreadyALink_IsSkipped() =>
        Assert.Empty(Find([Of("Person", 60, ("EmpID", i => 101 + i), ("MgrID", i => 101 + (i % 9)))], "EmpID: { identifier: true }\n  MgrID: { range: Person }"));

    [Fact]
    public void Find_HundredsOfThingsWithTheSameNumbers_StaysQuick()
    {
        // One table many things read, so the time is the comparing's and not the building's: slower machines, and the coverage run, have room.
        var (_, table) = Of("T", 1_000, ("Row_ID", i => 1_000 + i), ("Other_ID", i => 1_000 + (i % 500)), ("Third_ID", i => 1_000 + (i % 400)));
        var things = Enumerable.Range(0, 300).Select(n => new Sample($"T{n}", table)).ToList();
        var clock = System.Diagnostics.Stopwatch.StartNew();

        var found = Find(things);

        Assert.Equal(20, found.Count);
        Assert.InRange(clock.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(20));
    }

    [Theory]
    [InlineData(OntologySuggestionFinder.MaxComparisons, 2)]
    [InlineData(130, 1)]
    [InlineData(50, 0)]
    public void Find_ComparisonsUsedUp_LeavesTheRestAlone(int maxComparisons, int links)
    {
        // Each of the two columns takes 60 comparisons with the ID, and 9 more to count what they reach.
        IReadOnlyList<Sample> people = [Of("Person", 60, ("EmpID", i => 101 + i), ("MgrID", i => 101 + (i % 9)), ("Buddy_ID", i => 101 + (i % 9)))];

        var (found, _) = OntologySuggestionFinder.Find(Document(people), Rows(people), new OntologySampleChecker.PersonalValues(), TestContext.Current.CancellationToken, maxComparisons);

        Assert.Equal(links, found.Count(each => each.Kind == Link));
    }

    [Fact]
    public void Find_HundredsOfThingsWithLongTexts_StaysQuick()
    {
        // Notes of 4,000 characters are nobody's key, so they are never compared with an ID.
        var notes = Enumerable.Range(0, 1_000).Select(i => $"{i:0000}{new string('n', 3_996)}").ToList();
        var (_, table) = Of("Note", 1_000, ("Row_ID", i => 1_000 + i), ("Note_Key", i => notes[i]), ("First", i => notes[i % 500]), ("Second", i => notes[i % 400]));
        var things = Enumerable.Range(0, 300).Select(n => new Sample($"T{n}", table)).ToList();
        var clock = System.Diagnostics.Stopwatch.StartNew();

        var found = Find(things);

        Assert.DoesNotContain(found, each => each.Kind == Link);
        Assert.InRange(clock.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(20));
    }

    [Fact]
    public void Find_KeysLongerThanAHundredCharacters_AreNotLinks()
    {
        IReadOnlyList<OntologySuggestion> With(int length) => Find(
            [Of("Person", 60, ("EmpID", i => $"{i:000}".PadLeft(length, 'k')), ("MgrID", i => $"{i % 9:000}".PadLeft(length, 'k')))], "EmpID: { identifier: true }");

        Assert.Contains(With(100), each => each.Kind == Link);
        Assert.DoesNotContain(With(101), each => each.Kind == Link);
    }

    private static OntologySuggestion Only(OntologySuggestionKind kind, Sample sample) => Assert.Single(Find(sample), each => each.Kind == kind);

    private static IReadOnlyList<OntologySuggestion> Find(Sample sample) => Find([sample]);

    private static IReadOnlyList<OntologySuggestion> Find(IReadOnlyList<Sample> samples, string slots = "", string more = "", string extraClasses = "", string moreDetails = "") =>
        OntologySuggestionFinder.Find(Document(samples, slots, more, extraClasses, moreDetails), Rows(samples), new OntologySampleChecker.PersonalValues(), TestContext.Current.CancellationToken).Suggestions;

    private static Dictionary<string, Table> Rows(IReadOnlyList<Sample> samples) => samples.ToDictionary(each => each.Thing, each => each.Table);

    private static OntologyDocument Document(IReadOnlyList<Sample> samples, string slots = "", string more = "", string extraClasses = "", string moreDetails = "")
    {
        var yaml = new StringBuilder("name: test\nclasses:\n");
        foreach (var (thing, table) in samples)
        {
            yaml.Append(CultureInfo.InvariantCulture, $"  {thing}: {{ slots: [{string.Join(", ", table.Columns.Select(column => column.Name))}{moreDetails}], annotations: {{ neurail.source: db, neurail.table: {thing} }} }}\n");
        }

        yaml.Append(extraClasses).Append("slots:\n");
        foreach (var name in samples.SelectMany(each => each.Table.Columns).Select(column => column.Name).Distinct().Where(name => !$"\n  {slots}".Contains($"\n  {name}:", StringComparison.Ordinal)))
        {
            yaml.Append("  ").Append(name).Append(": {}\n");
        }

        yaml.Append("  ").Append(slots).Append('\n').Append(more).Append('\n');
        var read = OntologySerializer.Read(yaml.ToString());
        Assert.True(read.Document is not null, string.Join("; ", read.Issues.Select(issue => issue.Message)));
        return read.Document;
    }

    private static Sample Of(string thing, int rows, params (string Name, Func<int, object?> Value)[] columns) => new(thing, new Table(
        thing,
        [.. columns.Select(column => new TableColumn(column.Name, Table.TypeOf(Cell(column.Value(1))) ?? ColumnType.Text))],
        [.. Enumerable.Range(0, rows).Select(IReadOnlyList<object?> (i) => [.. columns.Select(column => Cell(column.Value(i)))])]));

    private static object? Cell(object? value) => value is int number ? (decimal)number : value;

    private sealed record Sample(string Thing, Table Table);
}
