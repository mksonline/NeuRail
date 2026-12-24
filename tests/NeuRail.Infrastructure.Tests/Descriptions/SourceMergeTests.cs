using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.Validation;
using NeuRail.Infrastructure.Descriptions;

namespace NeuRail.Infrastructure.Tests.Descriptions;

/// <summary>The edits laid over NeuRail's own description, and a changed document taken apart again (R6.8, M20).</summary>
public sealed class SourceMergeTests
{
    private static readonly SourceStructure Staff = new("db", "Staff", [new("id", "integer", Key: true), new("name"), new("contact"), new("team", "integer", Target: "Teams")], IsFile: false);
    private static readonly SourceStructure Teams = new("db", "Teams", [new("id", "integer", Key: true), new("name")], IsFile: false);

    [Fact]
    public void Take_NothingChanged_GivesNoEdits()
    {
        var merge = Merge();

        var taken = merge.Take(Text(merge.Document));

        Assert.Empty(taken.Problems);
        Assert.All(taken.Edits, edits => Assert.True(edits.IsEmpty));
        Assert.Equal(merge.Generated, merge.Document);
        Assert.Equal(Sensitivity.Confidential, OntologySensitivity.Label(merge.Document.SlotOf("Staff", "contact")!));
    }

    [Fact]
    public void Take_ThenDocument_GivesWhatWasSent()
    {
        var sent = Read("""
            classes:
              Person:
                description: Who works here
                aliases: [employee]
                slots: [id, full_name, phone, squad]
                annotations: { neurail.source: db, neurail.table: Staff, neurail.status: confirmed }
              Team:
                slots: [id, name]
                slot_usage: { name: { description: What it is called } }
                annotations: { neurail.source: db, neurail.table: Teams, neurail.status: draft }
            slots:
              id: { range: integer, identifier: true }
              full_name: { aliases: [called], annotations: { neurail.column: name, neurail.sensitivity: confidential } }
              phone:
                annotations: { neurail.column: contact, neurail.status: draft, neurail.sensitivity: internal, neurail.sensitivity_override: { from: confidential, reason: only test data } }
              squad: { range: Team, annotations: { neurail.column: team, neurail.status: confirmed } }
              name: {}
            """);

        var taken = Merge().Take(sent);
        var again = Merge(taken.Edits[0], taken.Edits[1]);

        Assert.Empty(taken.Problems);
        Assert.Empty(taken.Unreasoned);
        Assert.Equal([("Staff.contact confidential → internal", "only test data")], taken.Lowered);
        Assert.Equal(["name"], taken.Edits[0].Raised);
        Assert.Equal(["contact"], taken.Edits[0].Lowered);
        Assert.Equal((SourceEdits.Hidden, SourceEdits.Confirmed), (taken.Edits[0].Columns["contact"].Status, taken.Edits[0].Columns["team"].Status));
        Same(sent, again.Document);

        // What a save stored gives the same edits when it is saved again, and says no lowering twice.
        var second = again.Take(Text(again.Document));
        Assert.Equal(taken.Edits.Select(each => each.Write()), second.Edits.Select(each => each.Write()));
        Assert.Empty(second.Lowered);
    }

    [Fact]
    public void Take_ValueBackToNeuRails_DropsTheEdit()
    {
        var edits = new SourceEdits { Name = "Person", Columns = Columns(("name", new() { Name = "full_name", Description = "Who" }), ("contact", new() { Label = Sensitivity.Internal, Reason = "test" })) };
        var merge = Merge(edits);

        Assert.All(merge.Take(merge.Generated).Edits, each => Assert.True(each.IsEmpty));
    }

    [Fact]
    public void Take_SharedDetailOfTwoTables_ChangesOne()
    {
        var document = Merge().Document;
        var team = document.Classes["Team"];
        var sent = document with { Classes = document.Classes.SetItem("Team", team with { SlotUsage = team.SlotUsage.SetItem("name", new OntologySlot { Description = "What it is called" }) }) };

        var taken = Merge().Take(sent);

        Assert.True(taken.Edits[0].IsEmpty);
        Assert.Equal("What it is called", taken.Edits[1].Columns["name"].Description);
        Assert.Null(Merge(taken.Edits[0], taken.Edits[1]).Document.SlotOf("Staff", "name")!.Description);
    }

    [Theory]
    [InlineData("range: integer, identifier: true", "range: string, identifier: true", "its kind")]
    [InlineData("range: integer, identifier: true", "range: integer", "the ID")]
    [InlineData("name: {}", "name: { pattern: a+ }", "only its name")]
    [InlineData("name: {}", "name: { annotations: { neurail.label: Name } }", "only its name")]
    [InlineData("name: {}", "name: { annotations: { neurail.sensitivity: secret } }", "its tag must be")]
    [InlineData("slots: [id, name, contact, team]", "slots: [id, name, team]", "reads the column contact is gone")]
    [InlineData("slots: [id, name, contact, team]", "slots: [id, name, contact, team, extra]", "Staff.extra reads no column")]
    [InlineData("slots: [id, name, contact, team]", "slots: [id, name, contact, team, extra2]", "more than one detail reads the column name")]
    [InlineData("range: Team", "range: Staff", "its kind")]
    [InlineData("neurail.table: Staff", "neurail.table: Teams2", "Staff must stay")]
    [InlineData("  Staff:", "  Other: { slots: [id] }\n  Staff:", "Other was added")]
    [InlineData("  Staff:", "  Staff:\n    is_a: Team", "only its name, other names, description and status")]
    [InlineData("slots:\n  id:", "enums: { Size: { permissible_values: { s: {} } } }\nslots:\n  id:", "types and allowed values")]
    [InlineData("  name: {}", "  name: {}\n  loose: {}", "loose belongs to no thing")]
    public void Take_WhatCantBeKept_NamesIt(string from, string to, string says)
    {
        const string Yaml = """
            classes:
              Staff:
                slots: [id, name, contact, team]
                annotations: { neurail.source: db, neurail.table: Staff, neurail.status: draft }
              Team:
                slots: [id, name]
                annotations: { neurail.source: db, neurail.table: Teams, neurail.status: draft }
            slots:
              id: { range: integer, identifier: true }
              name: {}
              contact: { annotations: { neurail.sensitivity: confidential } }
              team: { range: Team, annotations: { neurail.column: team, neurail.status: draft } }
            """;
        var text = Yaml.ReplaceLineEndings("\n");
        Assert.Empty(Merge().Take(Read(text)).Problems);
        var changed = text.Replace(from, to, StringComparison.Ordinal);
        Assert.NotEqual(text, changed);
        changed += to.Contains("extra2", StringComparison.Ordinal) ? "\n  extra2: { annotations: { neurail.column: name } }" : to.Contains("extra", StringComparison.Ordinal) ? "\n  extra: {}" : string.Empty;

        Assert.Contains(Merge().Take(Read(changed)).Problems, problem => problem.Contains(says, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("contact", "internal", null)]
    [InlineData("contact", "public", "")]
    [InlineData("name", "public", null)]
    public void Take_LowerWithNoReason_AsksForOne(string detail, string label, string? reason)
    {
        var document = Merge().Document;
        var slot = document.Slots[detail].WithAnnotation(OntologyAnnotations.Sensitivity, label);
        slot = reason is null ? slot : slot with { Annotations = slot.Annotations.SetItem(OntologyAnnotations.SensitivityOverride, OntologyValue.Map(OntologyMap.Of(("reason", OntologyValue.Of(reason))))) };

        Assert.Contains($"Staff.{detail}", Merge().Take(document with { Slots = document.Slots.SetItem(detail, slot) }).Unreasoned);
    }

    [Fact]
    public void Take_ARaisedTagTakenAway_AsksForAReason()
    {
        var merge = Merge(new SourceEdits { Columns = Columns(("name", new() { Label = Sensitivity.Confidential })) });

        Assert.Equal(["Staff.name"], merge.Take(merge.Generated).Unreasoned);
    }

    [Fact]
    public void Take_RenamedToASensitiveName_IsMaskedAsTheDocumentShows()
    {
        var document = Merge().Document;
        var staff = document.Classes["Staff"];
        var sent = document with
        {
            Slots = document.Slots.SetItem("email", new OntologySlot().WithAnnotation(OntologyAnnotations.Column, "name")),
            Classes = document.Classes.SetItem("Staff", staff with { Slots = ["id", "email", "contact", "team"] }),
        };

        Assert.Equal(["name"], Merge().Take(sent).Edits[0].Raised);
    }

    [Fact]
    public void Take_AConfirmedLinkWhereItsTableIsntShown_StaysConfirmed()
    {
        var edits = new SourceEdits { Columns = Columns(("team", new() { Status = SourceEdits.Confirmed })) };
        var alone = new SourceMerge([new MergeObject(Staff, edits, new HashSet<string>())]);

        Assert.Equal(SourceEdits.Confirmed, alone.Take(alone.Document).Edits[0].Columns["team"].Status);
        Assert.Equal(SourceEdits.Confirmed, Merge(edits).Take(Merge(edits).Document).Edits[0].Columns["team"].Status);
    }

    [Fact]
    public void Document_AColumnIsGone_StaysUntilItsDetailIsTakenAway()
    {
        var edits = new SourceEdits { Columns = Columns(("old", new() { Name = "former", Kind = "integer" }), ("name", new() { Name = "contact" })) };
        var merge = Merge(edits);

        // The name a person gave stays theirs; NeuRail's own that is the same gets a number.
        Assert.Equal(["id", "contact", "contact2", "team", "former"], merge.Document.Classes["Staff"].Slots);
        Assert.DoesNotContain("former", merge.Generated.Classes["Staff"].Slots);
        Assert.Equal(edits.Columns.Keys.Order(), merge.Take(merge.Document).Edits[0].Columns.Keys.Order());
        var warning = Assert.Single(OntologyValidator.Default.Validate(merge.Document, OntologyValidationContext.Empty with { Suggested = merge.Generated }), issue => issue.Code == IssueCodes.OntologyUnknownColumn);
        Assert.Contains("former", warning.Message, StringComparison.Ordinal);

        var staff = merge.Document.Classes["Staff"];
        var without = merge.Document with { Slots = merge.Document.Slots.Remove("former"), Classes = merge.Document.Classes.SetItem("Staff", staff with { Slots = [.. staff.Slots.SkipLast(1)] }) };
        Assert.Equal(["name"], merge.Take(without).Edits[0].Columns.Keys);
    }

    private static SourceMerge Merge(SourceEdits? staff = null, SourceEdits? teams = null) =>
        new([new MergeObject(Staff, staff ?? SourceEdits.None, new HashSet<string> { "contact" }), new MergeObject(Teams, teams ?? SourceEdits.None, new HashSet<string>())]);

    private static Dictionary<string, ColumnEdit> Columns(params (string Column, ColumnEdit Edit)[] edits) => edits.ToDictionary(each => each.Column, each => each.Edit);

    // With the head every document of this source has.
    private static OntologyDocument Read(string yaml) =>
        Text(OntologySerializer.Read(yaml, OntologyFormat.Yaml).Document! is var read ? read with { Id = Merge().Document.Id, Name = Merge().Document.Name, Imports = Merge().Document.Imports } : read);

    private static OntologyDocument Text(OntologyDocument document) => OntologySerializer.Read(OntologySerializer.Write(document, OntologyFormat.Yaml), OntologyFormat.Yaml).Document!;

    private static void Same(OntologyDocument expected, OntologyDocument actual)
    {
        Assert.Equal(expected.Classes.Keys, actual.Classes.Keys);
        foreach (var thing in expected.Classes.Keys)
        {
            Assert.Equal(expected.SlotNamesOf(thing), actual.SlotNamesOf(thing));
            Assert.Equal((expected.Classes[thing].Description, expected.Classes[thing].IsConfirmed), (actual.Classes[thing].Description, actual.Classes[thing].IsConfirmed));
            Assert.Equal(expected.Classes[thing].Aliases, actual.Classes[thing].Aliases);
            foreach (var slot in expected.SlotNamesOf(thing))
            {
                var (one, other) = (expected.SlotOf(thing, slot)!, actual.SlotOf(thing, slot)!);
                Assert.Equal((one.Range, one.Description, OntologySensitivity.Of(slot, one), OntologyNames.ColumnOf(slot, one)), (other.Range, other.Description, OntologySensitivity.Of(slot, other), OntologyNames.ColumnOf(slot, other)));
                Assert.Equal(one.Aliases, other.Aliases);
                Assert.Equal(expected.IsConfirmed(thing, slot), actual.IsConfirmed(thing, slot));
            }
        }
    }
}
