using NeuRail.Core.Ontology;
using NeuRail.Core.Validation;

namespace NeuRail.Core.Tests.Ontology;

/// <summary>Reading and writing ontologies (R2.19, spec §5.4): round trips, typing by key, layer-1 codes with positions.</summary>
public sealed class OntologySerializerTests
{
    public static TheoryData<string> Fixtures() => [.. NeuRail.TestKit.Fixtures.Ontologies];

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void Read_EveryFixture_HasNoErrors(string fixture)
    {
        var read = OntologySerializer.Read(NeuRail.TestKit.Fixtures.ReadOntology(fixture));

        Assert.True(read.Succeeded);
        Assert.DoesNotContain(read.Issues, issue => issue.Severity == IssueSeverity.Error);
    }

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void Write_YamlToJsonToYaml_ChangesNothing(string fixture)
    {
        var document = OntologySerializer.Read(NeuRail.TestKit.Fixtures.ReadOntology(fixture)).Document!;
        var yaml = OntologySerializer.Write(document, OntologyFormat.Yaml);

        var json = OntologySerializer.Write(OntologySerializer.Read(yaml, OntologyFormat.Yaml).Document!, OntologyFormat.Json);
        var fromJson = OntologySerializer.Read(json, OntologyFormat.Json);
        var back = OntologySerializer.Write(fromJson.Document!, OntologyFormat.Yaml);

        Assert.Equal(document, fromJson.Document);
        Assert.Equal(yaml, back);
        Assert.Equal(json, OntologySerializer.Write(OntologySerializer.Read(back).Document!, OntologyFormat.Json));
        Assert.DoesNotContain(fromJson.Issues, issue => issue.Severity == IssueSeverity.Error);
    }

    [Theory]
    [InlineData("sales.ontology.yaml")]
    [InlineData("invoices.ontology.yaml")]
    [InlineData("kitchen-sink.ontology.yaml")]
    [InlineData("minimal.ontology.json")]
    public void Read_DocumentWithoutTheNewKeys_WritesTheSameText(string fixture)
    {
        // Pinned before M18.1: a document that uses none of its keys is written as it was before them.
        var document = OntologySerializer.Read(NeuRail.TestKit.Fixtures.ReadOntology(fixture)).Document!;

        Assert.Equal(
            NeuRail.TestKit.Fixtures.ReadOntology($"Written.{fixture.Split('.')[0]}.written.yaml").ReplaceLineEndings("\n"),
            OntologySerializer.Write(document, OntologyFormat.Yaml));
    }

    [Fact]
    public void Read_SlotTitleAndAliases_AreTypedNotExtra()
    {
        var read = OntologySerializer.Read(NeuRail.TestKit.Fixtures.ReadOntology("hr.ontology.yaml"));

        Assert.Empty(read.Issues);
        var manager = read.Document!.Slots["manager"];
        Assert.Equal("reports to", manager.Title);
        Assert.Equal(["boss", "line manager"], manager.Aliases);
        Assert.Empty(manager.Extra);
        Assert.Equal(["employee number"], read.Document.Slots["emp_id"].Aliases);
    }

    [Fact]
    public void Write_SlotTitleAndAliases_RoundTripInYamlAndJson()
    {
        var document = OntologySerializer.Read("classes:\n  A:\n    slots: [b]\n    slot_usage:\n      b: { title: owns, aliases: [\"yes\", x] }\nslots:\n  b: { title: has, aliases: [c d], range: A }\n").Document!;

        foreach (var format in (OntologyFormat[])[OntologyFormat.Yaml, OntologyFormat.Json])
        {
            var again = OntologySerializer.Read(OntologySerializer.Write(document, format), format);
            Assert.Empty(again.Issues);
            Assert.Equal(document, again.Document);
        }

        Assert.Contains("title: has", OntologySerializer.Write(document, OntologyFormat.Yaml), StringComparison.Ordinal);
        Assert.NotEqual(document, document with { Slots = document.Slots.SetItem("b", document.Slots["b"] with { Aliases = [] }) });
        Assert.NotEqual(document, document with { Slots = document.Slots.SetItem("b", document.Slots["b"] with { Title = "is" }) });
    }

    [Fact]
    public void Read_SpecExample_TypesEveryKnownKey()
    {
        var document = OntologySerializer.Read(NeuRail.TestKit.Fixtures.ReadOntology("sales.ontology.yaml")).Document!;

        Assert.Equal("sales", document.Name);
        Assert.Equal(["linkml:types"], document.Imports);
        Assert.Equal(["Customer", "Order", "Contract"], document.Classes.Keys);
        Assert.Equal(["client", "account holder"], document.Classes["Customer"].Aliases);
        Assert.Equal("dbo.cust_mstr", document.Classes["Customer"].Annotation(OntologyAnnotations.Table));
        Assert.True(document.Slots["customer"].Required);
        Assert.False(document.Slots["customer"].Multivalued);
        Assert.Equal("0.97", document.Slots["customer"].Annotation(OntologyAnnotations.Match));
        Assert.True(document.IsLink(document.Slots["customer"]));
        Assert.False(document.Classes["Contract"].IsConfirmed);
    }

    [Fact]
    public void Read_ValuesTypedByKey_NotByYamlGuess()
    {
        var document = OntologySerializer.Read("""
            name: 123
            slots:
              a: { required: yes, multivalued: Off, minimum_cardinality: "2", annotations: { neurail.match: 0.97, x: true } }
            """).Document!;

        Assert.Equal("123", document.Name);
        Assert.True(document.Slots["a"].Required);
        Assert.False(document.Slots["a"].Multivalued);
        Assert.Equal(2, document.Slots["a"].MinimumCardinality);
        Assert.Equal(OntologyValue.Of("0.97"), document.Slots["a"].Annotations["neurail.match"]);
        Assert.Equal(OntologyValue.Of("true"), document.Slots["a"].Annotations["x"]);
    }

    [Fact]
    public void Write_AmbiguousText_IsQuoted()
    {
        var document = new OntologyDocument
        {
            Name = "yes",
            Description = "0.97",
            Imports = ["null", "linkml:types", "2026-03-01"],
            Slots = OntologyMap.Of(("a", new OntologySlot { Description = "", Pattern = "a: b", Range = "On" })),
        };

        var yaml = OntologySerializer.Write(document, OntologyFormat.Yaml);

        Assert.Contains("name: \"yes\"", yaml, StringComparison.Ordinal);
        Assert.Contains("description: \"0.97\"", yaml, StringComparison.Ordinal);
        Assert.Contains("imports: [\"null\", \"linkml:types\", \"2026-03-01\"]", yaml, StringComparison.Ordinal);
        Assert.Contains("range: \"On\"", yaml, StringComparison.Ordinal);
        Assert.Equal(document, OntologySerializer.Read(yaml).Document);
    }

    [Fact]
    public void Read_UnknownKeys_KeptWithAWarningAndWrittenBack()
    {
        var read = OntologySerializer.Read(NeuRail.TestKit.Fixtures.ReadOntology("kitchen-sink.ontology.yaml"));
        var document = read.Document!;

        Assert.Contains(read.Issues, issue => issue.Code == IssueCodes.OntologyUnsupportedKey && issue.Path == "title" && issue.Line == 3 && issue.Column == 1);
        Assert.Equal(OntologyValue.Number("1.2"), document.Extra["version"]);
        Assert.Equal(["Auditable"], document.Classes["Supplier"].Extra["mixins"].Items.Select(item => item.Text));
        var examples = document.Slots["kind"].Extra["examples"].Items.Select(item => item.Entries["value"]).ToList();
        Assert.Equal(
            [OntologyValueKind.Number, OntologyValueKind.Text, OntologyValueKind.Boolean, OntologyValueKind.Text, OntologyValueKind.Null, OntologyValueKind.Text, OntologyValueKind.Text],
            examples.Select(value => value.Kind));
        Assert.Equal(OntologyValueKind.Map, document.Classes["Supplier"].Annotations["neurail.sensitivity_override"].Kind);
        Assert.Equal("NCIT:C49487", document.Enums["supplier_status"].PermissibleValues["no"].Extra["meaning"].Text);
        Assert.Contains("mixins: [Auditable]", OntologySerializer.Write(document, OntologyFormat.Yaml), StringComparison.Ordinal);
    }

    [Fact]
    public void Read_Json_KeepsNumbersAsWritten()
    {
        var document = OntologySerializer.Read("""{ "name": "n", "version": 1.50, "big": 12345678901234567890 }""").Document!;

        Assert.Equal("1.50", document.Extra["version"].Text);
        Assert.Contains("\"big\": 12345678901234567890", OntologySerializer.Write(document, OntologyFormat.Json), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("name: [a\nclasses: {}", 1)]
    [InlineData("name: a\n  b: c\n", 2)]
    public void Read_InvalidYaml_FCH7001WithPosition(string yaml, int line)
    {
        var read = OntologySerializer.Read(yaml, OntologyFormat.Yaml);

        var issue = Assert.Single(read.Issues);
        Assert.False(read.Succeeded);
        Assert.Equal(IssueCodes.OntologyUnreadable, issue.Code);
        Assert.Equal(line, issue.Line);
        Assert.NotNull(issue.Column);
    }

    [Fact]
    public void Read_InvalidJson_FCH7001WithPosition()
    {
        var read = OntologySerializer.Read("{\n  \"name\": \"a\",\n  \"classes\": { ]\n}", OntologyFormat.Json);

        var issue = Assert.Single(read.Issues);
        Assert.Equal(IssueCodes.OntologyUnreadable, issue.Code);
        Assert.Equal(3, issue.Line);
        Assert.Equal(16, issue.Column);
    }

    [Theory]
    [InlineData("base: &b { a: 1 }\nother: *b\n", 1, 7)]
    [InlineData("classes:\n  A: !!map {}\n", 2, 6)]
    [InlineData("classes:\n  A:\n    <<: {}\n", 3, 5)]
    [InlineData("name: !custom x\n", 1, 7)]
    public void Read_AnchorsTagsAndMergeKeys_FCH7003(string yaml, int line, int column)
    {
        var issue = Assert.Single(OntologySerializer.Read(yaml).Issues, issue => issue.Code == IssueCodes.OntologyYamlFeature);

        Assert.Equal(IssueSeverity.Error, issue.Severity);
        Assert.Equal((line, column), (issue.Line, issue.Column));
    }

    [Fact]
    public void Read_Alias_FCH7003AtTheAlias()
    {
        var issues = OntologySerializer.Read("name: a\nother: *b\n").Issues;

        Assert.Contains(issues, issue => issue.Code is IssueCodes.OntologyYamlFeature or IssueCodes.OntologyUnreadable);
    }

    [Fact]
    public void Read_Comment_FCH7004WarningAtTheFirstComment()
    {
        var read = OntologySerializer.Read("name: a\n# a note\nclasses: # another\n  A: {}\n");

        var issue = Assert.Single(read.Issues);
        Assert.Equal(IssueCodes.OntologyCommentNotKept, issue.Code);
        Assert.Equal(IssueSeverity.Warning, issue.Severity);
        Assert.Equal(2, issue.Line);
        Assert.True(read.Document!.Classes.ContainsKey("A"));
    }

    [Theory]
    [InlineData("classes: [A, B]\n", "classes", 1, 10)]
    [InlineData("slots:\n  a:\n    required: maybe\n", "slots.a.required", 3, 15)]
    [InlineData("slots:\n  a: { minimum_cardinality: -1 }\n", "slots.a.minimum_cardinality", 2, 29)]
    [InlineData("imports: linkml:types\n", "imports", 1, 10)]
    [InlineData("classes:\n  A:\n    slots: [a, [b]]\n", "classes.A.slots[1]", 3, 16)]
    [InlineData("classes:\n  A: 3\n", "classes.A", 2, 6)]
    [InlineData("description: { a: 1 }\n", "description", 1, 14)]
    [InlineData("classes:\n  A:\n    annotations: [x]\n", "classes.A.annotations", 3, 18)]
    public void Read_WrongType_FCH7005AtTheValue(string yaml, string path, int line, int column)
    {
        var issue = Assert.Single(OntologySerializer.Read(yaml).Issues);

        Assert.Equal(IssueCodes.OntologyWrongType, issue.Code);
        Assert.Equal(path, issue.Path);
        Assert.Equal((line, column), (issue.Line, issue.Column));
    }

    [Fact]
    public void Read_ComplexKey_FCH7005()
    {
        Assert.Contains(OntologySerializer.Read("? [a, b]\n: c\n").Issues, issue => issue.Code == IssueCodes.OntologyWrongType);
    }

    [Fact]
    public void Read_TooLarge_FCH7006BeforeParsing()
    {
        var read = OntologySerializer.Read("description: " + new string('x', OntologyLimits.MaxBytes));

        Assert.False(read.Succeeded);
        Assert.Equal(IssueCodes.OntologyTooLarge, Assert.Single(read.Issues).Code);
    }

    [Fact]
    public void Read_TooManyClassesOrSlots_FCH7006()
    {
        var classes = string.Concat(Enumerable.Range(0, OntologyLimits.MaxClasses + 1).Select(i => $"  C{i}: {{}}\n"));
        var slots = string.Concat(Enumerable.Range(0, OntologyLimits.MaxSlots + 1).Select(i => $"  s{i}: {{}}\n"));

        var issues = OntologySerializer.Read("classes:\n" + classes + "slots:\n" + slots).Issues;

        Assert.Equal(["classes", "slots"], issues.Where(issue => issue.Code == IssueCodes.OntologyTooLarge).Select(issue => issue.Path));
    }

    [Theory]
    [InlineData(OntologyFormat.Yaml)]
    [InlineData(OntologyFormat.Json)]
    public void Read_TooDeep_FCH7006(OntologyFormat format)
    {
        var depth = OntologyLimits.MaxDepth + 2;
        var text = format == OntologyFormat.Json
            ? "{\"x\":" + string.Concat(Enumerable.Repeat("[", depth)) + string.Concat(Enumerable.Repeat("]", depth)) + "}"
            : "x: " + string.Concat(Enumerable.Repeat("[", depth)) + string.Concat(Enumerable.Repeat("]", depth));

        var read = OntologySerializer.Read(text, format);

        Assert.False(read.Succeeded);
        Assert.Contains(read.Issues, issue => issue.Code == IssueCodes.OntologyTooLarge);
    }

    [Theory]
    [InlineData("name: a\nname: b\n", OntologyFormat.Yaml, 2)]
    [InlineData("{\n\"name\": \"a\",\n\"name\": \"b\"\n}", OntologyFormat.Json, 3)]
    public void Read_DuplicateKey_FCH7007KeepsTheFirst(string text, OntologyFormat format, int line)
    {
        var read = OntologySerializer.Read(text, format);

        var issue = Assert.Single(read.Issues);
        Assert.Equal(IssueCodes.OntologyDuplicateKey, issue.Code);
        Assert.Equal(line, issue.Line);
        Assert.Equal("a", read.Document!.Name);
    }

    [Theory]
    [InlineData("", OntologyFormat.Yaml)]
    [InlineData("   ", OntologyFormat.Json)]
    [InlineData("just text", OntologyFormat.Yaml)]
    [InlineData("[1, 2]", OntologyFormat.Json)]
    [InlineData("name: a\n---\nname: b\n", OntologyFormat.Yaml)]
    public void Read_NotOneMapping_FCH7008(string text, OntologyFormat format)
    {
        var read = OntologySerializer.Read(text, format);

        Assert.False(read.Succeeded);
        Assert.Equal(IssueCodes.OntologyNotAMapping, Assert.Single(read.Issues).Code);
    }

    [Fact]
    public void Read_NullDefinitionsAndBom_ReadAsEmpty()
    {
        var read = OntologySerializer.Read("\uFEFFclasses:\n  A:\n  B: ~\nslots:\n  s:\nenums:\n  e:\n    permissible_values:\n      x:\n");

        Assert.Empty(read.Issues);
        Assert.Equal(new OntologyClass(), read.Document!.Classes["B"]);
        Assert.Equal(new OntologyPermissibleValue(), read.Document.Enums["e"].PermissibleValues["x"]);
    }

    [Fact]
    public void Positions_FindValueKeyAndParent()
    {
        var read = OntologySerializer.Read("classes:\n  A:\n    slots: [a, b]\n");

        Assert.Equal(new OntologySpan(3, 16, 3, 17), read.Positions.Find("classes.A.slots[1]"));
        Assert.Equal(2, read.Positions.FindKey("classes.A")!.Value.Line);
        Assert.Equal(3, read.Positions.Find("classes.A.slots[9]")!.Value.Line);
        Assert.Null(read.Positions.Find("enums.x"));
        Assert.Null(OntologyPositions.None.Find("classes"));
    }

    [Theory]
    [InlineData(OntologyFormat.Yaml, "  manager:", "slots.manager")]
    [InlineData(OntologyFormat.Yaml, "    title: reports to", "slots.manager.title")]
    [InlineData(OntologyFormat.Yaml, "  Employee:", "classes.Employee")]
    [InlineData(OntologyFormat.Yaml, "    slots: [emp_id", "classes.Employee.slots")]
    [InlineData(OntologyFormat.Yaml, "  first_name: {", "slots.first_name")]
    [InlineData(OntologyFormat.Json, "    \"manager\": {", "slots.manager")]
    public void PathAt_LineInsideAClassOrSlot_GivesItsPath(OntologyFormat format, string starts, string expected)
    {
        var text = NeuRail.TestKit.Fixtures.ReadOntology("hr.ontology.yaml");
        if (format == OntologyFormat.Json)
        {
            text = OntologySerializer.Write(OntologySerializer.Read(text).Document!, OntologyFormat.Json);
        }

        var line = Array.FindIndex(text.Split('\n'), each => each.StartsWith(starts, StringComparison.Ordinal)) + 1;

        Assert.Equal(expected, OntologySerializer.Read(text, format).Positions.PathAt(line));
    }

    [Fact]
    public void PathAt_ALineWithNothingOfItsOwn_IsThePartAroundIt()
    {
        var read = OntologySerializer.Read("{\n \"classes\": {\n  \"A\": {\n   \"slots\": [\n    \"a\"\n   ]\n  }\n }\n}\n");

        Assert.Equal("classes.A.slots", read.Positions.PathAt(6));
        Assert.Equal("classes.A", read.Positions.PathAt(7));
    }

    [Fact]
    public void PathAt_LineOutsideEverything_IsNull()
    {
        Assert.Null(OntologySerializer.Read("name: a\n").Positions.PathAt(0));
        Assert.Null(OntologySerializer.Read("name: a\n\n\n").Positions.PathAt(9));
        Assert.Null(OntologyPositions.None.PathAt(1));
    }

    [Theory]
    [InlineData("  { \"a\": 1 }", OntologyFormat.Json)]
    [InlineData("\uFEFF{}", OntologyFormat.Json)]
    [InlineData("name: a", OntologyFormat.Yaml)]
    public void Detect_FindsTheFormat(string text, OntologyFormat format) => Assert.Equal(format, OntologySerializer.Detect(text));

    [Fact]
    public void Write_Empty_IsAnEmptyMapping()
    {
        Assert.Equal("{}\n", OntologySerializer.Write(OntologyDocument.Empty, OntologyFormat.Yaml));
        Assert.Equal("{}\n", OntologySerializer.Write(OntologyDocument.Empty, OntologyFormat.Json));
    }

    [Fact]
    public void Write_LongListAndListOfMaps_UseBlockStyle()
    {
        var names = Enumerable.Range(0, 30).Select(i => $"slot_number_{i}").ToList();
        var document = new OntologyDocument
        {
            Classes = OntologyMap.Of(("A", new OntologyClass { Slots = names })),
            Extra = OntologyMap.Of(("list", OntologyValue.List([OntologyValue.Map(OntologyMap.Of(("k", OntologyValue.Of("v")))), OntologyValue.List([])]))),
        };

        var yaml = OntologySerializer.Write(document, OntologyFormat.Yaml);

        Assert.Contains("    slots:\n      - slot_number_0\n", yaml, StringComparison.Ordinal);
        Assert.Equal(document, OntologySerializer.Read(yaml).Document);
    }

    [Fact]
    public void Read_KeysWrittenAsNothing_ReadAsUnset()
    {
        const string yaml = """
            id: https://neurail.local/onto/nulls
            name: Nulls
            description: ~
            imports: ~
            classes:
              Thing:
                description: ~
                aliases: ~
                slots: ~
                annotations: ~
                slot_usage: ~
            slots:
              id:
                identifier: ~
                required: ~
                minimum_cardinality: ~
                range: ~
                annotations:
                  neurail.flag: FALSE
            types:
              money:
                uri: ~
                typeof: decimal
            enums: ~
            """;

        var read = OntologySerializer.Read(yaml, OntologyFormat.Yaml);

        Assert.DoesNotContain(read.Issues, issue => issue.Severity == IssueSeverity.Error);
        var document = read.Document!;
        Assert.Null(document.Description);
        Assert.Empty(document.Imports);
        Assert.Empty(document.Classes["Thing"].Slots);
        Assert.Null(document.Slots["id"].Identifier);
        Assert.Null(document.Slots["id"].MinimumCardinality);
        Assert.Equal(OntologyValue.Of("FALSE"), document.Slots["id"].Annotations["neurail.flag"]);
        Assert.Equal("decimal", document.Types["money"].TypeOf);
        Assert.Null(document.Types["money"].Uri);
        Assert.Empty(document.Enums);
    }
}
