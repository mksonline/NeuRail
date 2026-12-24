using NeuRail.Core.Ontology;
using NeuRail.Web.Client.Ontologies;

namespace NeuRail.Web.Client.Tests.Ontologies;

/// <summary>The names people gave on a source, taken when its table enters a map (R6.12).</summary>
public sealed class SourceNamesTests
{
    private const string Guess = """
        classes:
          Emp: { slots: [id, nm, dept], annotations: { neurail.source: hr-db, neurail.table: EMP, neurail.status: draft } }
          Dept: { slots: [id, nm], annotations: { neurail.source: hr-db, neurail.table: DEPT, neurail.status: draft } }
        slots:
          id: { identifier: true }
          nm: {}
          dept: { range: Dept, annotations: { neurail.status: draft } }
        """;

    private const string Said = """
        classes:
          Employee:
            slots: [name, department]
            slot_usage:
              name: { annotations: { neurail.column: nm } }
              department: { annotations: { neurail.column: dept } }
            annotations: { neurail.source: HR-DB, neurail.table: EMP, neurail.status: confirmed }
          DEPT: { slots: [nm], annotations: { neurail.source: hr-db, neurail.table: DEPT } }
        """;

    private static OntologyDocument Read(string yaml) => OntologySerializer.Read(yaml.ReplaceLineEndings("\n")).Document!;

    [Fact]
    public void Given_ATableNotOnTheMap_TakesNamesAndConfirmation()
    {
        var given = SourceNames.Given(Read(Guess), Read(Said), new OntologyDocument());

        Assert.Equal(["Employee", "Dept"], given.Classes.Keys);
        Assert.Equal(["id", "name", "department"], given.SlotNamesOf("Employee"));
        Assert.Equal(["id", "nm"], given.SlotNamesOf("Dept"));
        Assert.Equal(("nm", "dept"), (given.SlotOf("Employee", "name")!.Annotation(OntologyAnnotations.Column), given.SlotOf("Employee", "department")!.Annotation(OntologyAnnotations.Column)));
        Assert.Equal((true, false), (given.Classes["Employee"].IsConfirmed, given.Classes["Dept"].IsConfirmed));
    }

    [Fact]
    public void Given_ATableOnTheMapUnderItsOwnName_StaysAsItWas()
    {
        var guess = Read(Guess);

        Assert.Same(guess, SourceNames.Given(guess, Read(Said), guess));
        Assert.Same(guess, SourceNames.Given(guess, new OntologyDocument(), null));
    }

    [Fact]
    public void Given_ATableOnTheMapUnderTheGivenName_TakesItAgain()
    {
        var map = SourceNames.Given(Read(Guess), Read(Said), null);

        var given = SourceNames.Given(Read(Guess), Read(Said), map);

        Assert.Equal(["Employee", "Dept"], given.Classes.Keys);
        Assert.Equal(["id", "name", "department"], given.SlotNamesOf("Employee"));
        // A person's own confirming on the map isn't NeuRail's guess.
        Assert.False(given.Classes["Employee"].IsConfirmed);
    }

    [Fact]
    public void Given_ANameThatIsTaken_IsLeftOut()
    {
        var given = SourceNames.Given(Read(Guess), Read(Said.Replace("Employee:", "Dept:", StringComparison.Ordinal).Replace("name: {", "id: {", StringComparison.Ordinal).Replace("[name,", "[id,", StringComparison.Ordinal)), null);

        Assert.Equal(["Emp", "Dept"], given.Classes.Keys);
        Assert.Equal(["id", "nm", "department"], given.SlotNamesOf("Emp"));
    }
}
