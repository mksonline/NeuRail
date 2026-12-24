using NeuRail.Core.Ontology;
using NeuRail.Core.Validation;

namespace NeuRail.Core.Tests.Ontology;

/// <summary>Layers 2 and 3 of ontology validation (spec §5.5): a test per FCH71xx and FCH72xx code, with its line and column.</summary>
public sealed class OntologyValidatorTests
{
    private static ValidationIssue Single(string yaml, string code, OntologyValidationContext? context = null)
    {
        var result = OntologyValidator.Default.Check(yaml, OntologyFormat.Yaml, context);
        return Assert.Single(result.Issues, issue => issue.Code == code);
    }

    [Theory]
    [MemberData(nameof(OntologySerializerTests.Fixtures), MemberType = typeof(OntologySerializerTests))]
    public void Validate_EveryFixture_HasNoErrors(string fixture)
    {
        var document = OntologySerializer.Read(NeuRail.TestKit.Fixtures.ReadOntology(fixture)).Document!;

        Assert.DoesNotContain(OntologyValidator.Default.Validate(document), issue => issue.Severity == IssueSeverity.Error);
    }

    [Fact]
    public void Check_TypoInRange_FCH7101UnderlinedWithASuggestion()
    {
        var issue = Single("classes:\n  Customer:\n    slots: [id]\nslots:\n  id: { identifier: true }\n  customer:\n    range: Custmer\n", IssueCodes.OntologyUndefinedRange);

        Assert.Equal(IssueSeverity.Error, issue.Severity);
        Assert.Equal("slots.customer.range", issue.Path);
        Assert.Equal((7, 12), (issue.Line, issue.Column));
        Assert.Contains("Customer", issue.Recommendation, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("default_range: strng\n", "default_range")]
    [InlineData("types:\n  code: { typeof: Customer }\n", "types.code.typeof")]
    [InlineData("classes:\n  A:\n    slots: [s]\n    slot_usage:\n      s: { range: nope }\nslots:\n  s: {}\n", "classes.A.slot_usage.s.range")]
    public void Check_UndefinedRangeElsewhere_FCH7101(string yaml, string path) =>
        Assert.Equal(path, Single(yaml, IssueCodes.OntologyUndefinedRange).Path);

    [Fact]
    public void Check_RangeOfTypeEnumOrBuiltIn_IsFine()
    {
        var result = OntologyValidator.Default.Check(
            "types:\n  code: { typeof: string }\nenums:\n  status: {}\nslots:\n  a: { range: code }\n  b: { range: status }\n  c: { range: date }\n", OntologyFormat.Yaml);

        Assert.Empty(result.Issues);
    }

    [Fact]
    public void Check_UndefinedSlot_FCH7102()
    {
        var issue = Single("classes:\n  A:\n    slots: [name, nmae]\nslots:\n  name: {}\n", IssueCodes.OntologyUndefinedSlot);

        Assert.Equal("classes.A.slots[1]", issue.Path);
        Assert.Equal((3, 19), (issue.Line, issue.Column));
    }

    [Fact]
    public void Check_UndefinedClass_FCH7103()
    {
        Assert.Equal("classes.A.is_a", Single("classes:\n  A: { is_a: Thing }\n", IssueCodes.OntologyUndefinedClass).Path);
    }

    [Theory]
    [InlineData("imports: [\"not a name\"]\n", null)]
    [InlineData("imports: [missing]\n", "other")]
    public void Check_UndefinedImport_FCH7104(string yaml, string? existing)
    {
        var context = new OntologyValidationContext { ResolveImport = name => name == existing ? OntologyDocument.Empty : null };

        Assert.Equal("imports[0]", Single(yaml, IssueCodes.OntologyUndefinedImport, existing is null ? null : context).Path);
    }

    [Fact]
    public void Check_ImportedNames_CanBeUsed()
    {
        var shared = OntologySerializer.Read("classes:\n  Customer: {}\nslots:\n  name: {}\n").Document!;
        var context = new OntologyValidationContext { ResolveImport = name => name == "shared" ? shared : null };

        var result = OntologyValidator.Default.Check("imports: [linkml:types, shared]\nclasses:\n  Order: { slots: [name, customer] }\nslots:\n  customer: { range: Customer }\n", OntologyFormat.Yaml, context);

        Assert.DoesNotContain(result.Issues, issue => issue.Severity == IssueSeverity.Error);
    }

    [Fact]
    public void Check_ImportCycle_FCH7203()
    {
        var a = OntologySerializer.Read("name: a\nimports: [b]\n").Document!;
        var b = OntologySerializer.Read("name: b\nimports: [a]\n").Document!;
        var context = new OntologyValidationContext { ResolveImport = name => name == "a" ? a : name == "b" ? b : null };

        Assert.Equal("imports[0]", Single("name: a\nimports: [b]\n", IssueCodes.OntologyImportCycle, context).Path);
    }

    [Fact]
    public void Check_ImportsTooDeep_FCH7006()
    {
        var context = new OntologyValidationContext
        {
            ResolveImport = name => int.TryParse(name.AsSpan(1), out var level) ? new OntologyDocument { Imports = [$"n{level + 1}"] } : null,
        };

        Assert.Equal("imports[0]", Single("imports: [n1]\n", IssueCodes.OntologyTooLarge, context).Path);
    }

    [Theory]
    [InlineData("classes:\n  Status: {}\nenums:\n  Status: {}\n", "enums.Status")]
    [InlineData("classes:\n  Customer: {}\n  customer: {}\n", "classes.customer")]
    [InlineData("slots:\n  name: {}\n  Name: {}\n", "slots.Name")]
    public void Check_NamesClash_FCH7105(string yaml, string path) => Assert.Equal(path, Single(yaml, IssueCodes.OntologyDuplicateName).Path);

    [Fact]
    public void Check_LinkToClassWithoutIdentifier_FCH7106Warning()
    {
        var issue = Single("classes:\n  A: { slots: [b] }\n  B: {}\nslots:\n  b: { range: B }\n", IssueCodes.OntologyLinkWithoutIdentifier);

        Assert.Equal(IssueSeverity.Warning, issue.Severity);
        Assert.Equal("slots.b.range", issue.Path);
    }

    [Fact]
    public void Check_UnknownSource_FCH7107Warning()
    {
        var context = new OntologyValidationContext { Sources = new HashSet<string>(["invoices", "$store:contracts"]) };

        var issue = Single("classes:\n  A:\n    annotations: { neurail.source: sales }\n", IssueCodes.OntologyUnknownSource, context);

        Assert.Equal(IssueSeverity.Warning, issue.Severity);
        Assert.Equal("classes.A.annotations.neurail.source", issue.Path);
    }

    [Theory]
    [InlineData("classes:\n  A:\n    annotations: { neurail.source: db, neurail.table: custmers }\n", "classes.A.annotations.neurail.table")]
    [InlineData("classes:\n  A:\n    slots: [nme]\n    annotations: { neurail.source: db, neurail.table: customers }\nslots:\n  nme: {}\n", "classes.A.slots[0]")]
    [InlineData("classes:\n  A:\n    slots: [n]\n    annotations: { neurail.source: db, neurail.table: customers }\nslots:\n  n: { annotations: { neurail.column: nme } }\n", "slots.n.annotations.neurail.column")]
    public void Check_TableOrColumnNotInSource_FCH7108Warning(string yaml, string path)
    {
        var suggested = OntologySerializer.Read("classes:\n  Customer:\n    slots: [id, name]\n    annotations: { neurail.source: db, neurail.table: customers }\nslots:\n  id: {}\n  name: {}\n").Document!;

        var issue = Single(yaml, IssueCodes.OntologyUnknownColumn, new OntologyValidationContext { Suggested = suggested });

        Assert.Equal(IssueSeverity.Warning, issue.Severity);
        Assert.Equal(path, issue.Path);
    }

    [Theory]
    [InlineData("classes:\n  A:\n    annotations: { neurail.source: \"Server=db;Password=hunter2;\" }\n", "classes.A.annotations.neurail.source")]
    [InlineData("description: \"postgres://admin:s3cret@db.example/sales\"\n", "description")]
    [InlineData("x:\n  - token: ghp_abcdefghijklmnopqrstuvwxyz0123456789\n", "x[0].token")]
    [InlineData("slots:\n  a:\n    annotations:\n      neurail.path: \"sk-abcdefghijklmnopqrstuvwx\"\n", "slots.a.annotations.neurail.path")]
    [InlineData("\"Data Source=x;User Id=sa\": 1\n", "Data Source=x;User Id=sa")]
    public void Check_SecretLookingValue_FCH7109Error(string yaml, string path)
    {
        var issue = Single(yaml, IssueCodes.OntologySecret);

        Assert.Equal(IssueSeverity.Error, issue.Severity);
        Assert.Equal(path, issue.Path);
    }

    [Theory]
    [InlineData("description: The customer's access token never appears here.\n")]
    [InlineData("description: \"Server room location; see the map.\"\n")]
    public void Check_OrdinaryWords_AreNotSecrets(string yaml) =>
        Assert.DoesNotContain(OntologyValidator.Default.Check(yaml, OntologyFormat.Yaml).Issues, issue => issue.Code == IssueCodes.OntologySecret);

    [Theory]
    [InlineData("classes:\n  \" padded\": {}\n")]
    [InlineData("slots:\n  \"a\\tb\": {}\n")]
    [InlineData("classes:\n  A:\n    annotations: { \"\": x }\n")]
    public void Check_BadName_FCH7110(string yaml) => Single(yaml, IssueCodes.OntologyInvalidName);

    [Fact]
    public void Check_LongName_FCH7110()
    {
        Single($"enums:\n  {new string('e', OntologyLimits.MaxNameLength + 1)}: {{}}\n", IssueCodes.OntologyInvalidName);
    }

    [Fact]
    public void Check_UsageWithoutSlot_FCH7111Warning()
    {
        var issue = Single("classes:\n  A:\n    slot_usage:\n      s: {}\n", IssueCodes.OntologyUsageWithoutSlot);

        Assert.Equal(IssueSeverity.Warning, issue.Severity);
        Assert.Equal("classes.A.slot_usage.s", issue.Path);
    }

    [Theory]
    [InlineData("classes:\n  A:\n    annotations: { neurail.status: maybe }\n", "classes.A.annotations.neurail.status")]
    [InlineData("slots:\n  a:\n    annotations: { neurail.sensitivity: secret }\n", "slots.a.annotations.neurail.sensitivity")]
    [InlineData("classes:\n  A:\n    slots: [a]\n    slot_usage:\n      a:\n        annotations: { neurail.status: { x: 1 } }\nslots:\n  a: {}\n", "classes.A.slot_usage.a.annotations.neurail.status")]
    public void Check_UnknownAnnotationValue_FCH7112(string yaml, string path) => Assert.Equal(path, Single(yaml, IssueCodes.OntologyInvalidAnnotation).Path);

    [Fact]
    public void Check_RepeatedItem_FCH7113Warning()
    {
        var issue = Single("classes:\n  A:\n    aliases: [client, Client]\n", IssueCodes.OntologyRepeatedItem);

        Assert.Equal("classes.A.aliases[1]", issue.Path);
    }

    [Theory]
    [InlineData("slots:\n  a: { pattern: \"[a-\" }\n", "slots.a.pattern")]
    [InlineData("types:\n  t: { typeof: string, pattern: \"(\" }\n", "types.t.pattern")]
    public void Check_InvalidPattern_FCH7009(string yaml, string path) => Assert.Equal(path, Single(yaml, IssueCodes.OntologyInvalidPattern).Path);

    [Theory]
    [InlineData("slots:\n  a: { multivalued: false, maximum_cardinality: 3 }\n", "slots.a.multivalued")]
    [InlineData("slots:\n  a: { required: true, minimum_cardinality: 0 }\n", "slots.a.minimum_cardinality")]
    [InlineData("classes:\n  A:\n    slots: [a]\n    slot_usage:\n      a: { required: false }\nslots:\n  a: { required: true }\n", "classes.A.slot_usage.a")]
    [InlineData("classes:\n  A:\n    slots: [a]\n    slot_usage:\n      a: { multivalued: true }\nslots:\n  a: { multivalued: false }\n", "classes.A.slot_usage.a")]
    [InlineData("classes:\n  A:\n    slots: [a]\n    slot_usage:\n      a: { maximum_cardinality: 9 }\nslots:\n  a: { multivalued: true, maximum_cardinality: 3 }\n", "classes.A.slot_usage.a")]
    [InlineData("classes:\n  A:\n    slots: [a]\n    slot_usage:\n      a: { minimum_cardinality: 1 }\nslots:\n  a: { multivalued: true, minimum_cardinality: 2 }\n", "classes.A.slot_usage.a")]
    public void Check_CardinalityConflict_FCH7201(string yaml, string path) => Assert.Equal(path, Single(yaml, IssueCodes.OntologyCardinalityConflict).Path);

    [Fact]
    public void Check_InheritanceCycle_FCH7202Once()
    {
        var issue = Single("classes:\n  A: { is_a: B }\n  B: { is_a: C }\n  C: { is_a: A }\n", IssueCodes.OntologyInheritanceCycle);

        Assert.Contains("A → B → C → A", issue.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("slots:\n  a: { multivalued: true, minimum_cardinality: 3, maximum_cardinality: 2 }\n", "slots.a.minimum_cardinality")]
    [InlineData("classes:\n  A:\n    slots: [a]\n    slot_usage:\n      a: { multivalued: true, minimum_cardinality: 3, maximum_cardinality: 2 }\n", "classes.A.slot_usage.a.minimum_cardinality")]
    public void Check_MinAboveMax_FCH7204(string yaml, string path) => Assert.Equal(path, Single(yaml, IssueCodes.OntologyMinAboveMax).Path);

    [Fact]
    public void Check_LinkJoinsNumberToText_FCH7205()
    {
        var issue = Single(
            "classes:\n  Customer: { slots: [id] }\n  Invoice: { slots: [customer_ref, customer] }\nslots:\n  id: { identifier: true, range: integer }\n"
            + "  customer_ref: { range: string, annotations: { neurail.column: cust } }\n  customer: { range: Customer, annotations: { neurail.column: cust } }\n",
            IssueCodes.OntologyTypeMismatch);

        Assert.Equal("slots.customer", issue.Path);
        Assert.Contains("number", issue.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Check_NumberIdToAFileName_IsNoMismatch()
    {
        // 101.jpg is employee 101's, though a file's name is text (M21).
        const string yaml = "classes:\n  Photo:\n    slots: [name]\n    annotations: { neurail.source: \"$store:HR\", neurail.table: photos/ }\n  Employee: { slots: [EmpID, photo] }\nslots:\n"
            + "  name: { identifier: true, range: string }\n  EmpID: { range: integer }\n  photo: { range: Photo, annotations: { neurail.column: EmpID } }\n";

        Assert.DoesNotContain(OntologyValidator.Default.Check(yaml, OntologyFormat.Yaml).Issues, issue => issue.Code == IssueCodes.OntologyTypeMismatch);
        Single(yaml.Replace("photos/", "photos.csv", StringComparison.Ordinal), IssueCodes.OntologyTypeMismatch);
    }

    [Theory]
    [InlineData("photos", 0)]
    [InlineData("hr/photos", 0)]
    [InlineData("photo", 1)]
    public void Check_ACardFromBeforeFoldersCouldBeRead_IsNoUnknownTable(string table, int expected)
    {
        var suggested = OntologySerializer.Read("classes:\n  Photo:\n    slots: [name]\n    annotations: { neurail.source: \"$store:HR\", neurail.table: hr/photos/ }\nslots:\n  name: {}\n").Document!;
        var yaml = $"classes:\n  Picture:\n    slots: [taken_on]\n    annotations: {{ neurail.source: \"$store:HR\", neurail.table: {table} }}\nslots:\n  taken_on: {{}}\n";

        Assert.Equal(expected, OntologyValidator.Default.Check(yaml, OntologyFormat.Yaml, new OntologyValidationContext { Suggested = suggested }).Issues.Count(issue => issue.Code == IssueCodes.OntologyUnknownColumn));
    }

    [Fact]
    public void Check_LinkColumnTypeFromSuggestion_FCH7205()
    {
        var suggested = OntologySerializer.Read(
            "classes:\n  Invoice:\n    slots: [cust]\n    annotations: { neurail.source: db, neurail.table: invoices }\nslots:\n  cust: { range: string }\n").Document!;

        Single(
            "classes:\n  Customer: { slots: [id] }\n  Invoice:\n    slots: [customer]\n    annotations: { neurail.source: db, neurail.table: invoices }\n"
            + "slots:\n  id: { identifier: true, range: integer }\n  customer: { range: Customer, annotations: { neurail.column: cust } }\n",
            IssueCodes.OntologyTypeMismatch,
            new OntologyValidationContext { Suggested = suggested });
    }

    [Fact]
    public void Check_TwoIdentifiers_FCH7206()
    {
        Assert.Equal("classes.A", Single("classes:\n  A: { slots: [a, b] }\nslots:\n  a: { identifier: true }\n  b: { identifier: true }\n", IssueCodes.OntologyTwoIdentifiers).Path);
    }

    [Theory]
    [InlineData("classes:\n  A: { aliases: [client] }\n  B: { aliases: [client] }\n", "classes.B.aliases[0]")]
    [InlineData("classes:\n  A: {}\n  B: { aliases: [a] }\n", "classes.B.aliases[0]")]
    public void Check_AliasReused_FCH7207(string yaml, string path) => Assert.Equal(path, Single(yaml, IssueCodes.OntologyAliasReused).Path);

    [Fact]
    public void Check_IdentifierMultivalued_FCH7208()
    {
        Assert.Equal("slots.a.multivalued", Single("slots:\n  a: { identifier: true, multivalued: true }\n", IssueCodes.OntologyIdentifierMultivalued).Path);
    }

    [Fact]
    public void Check_UnreadableText_ReturnsTheReadIssuesOnly()
    {
        var result = OntologyValidator.Default.Check("{ broken", OntologyFormat.Json);

        Assert.False(result.Succeeded);
        Assert.Equal(IssueCodes.OntologyUnreadable, Assert.Single(result.Issues).Code);
    }

    [Fact]
    public void Validate_ManyIssues_CappedWithANote()
    {
        var classes = string.Concat(Enumerable.Range(0, OntologyLimits.MaxIssues + 10).Select(i => $"  C{i}: {{ is_a: Missing{i} }}\n"));

        var issues = OntologyValidator.Default.Check("classes:\n" + classes, OntologyFormat.Yaml).Issues;

        Assert.Equal(OntologyLimits.MaxIssues + 1, issues.Count);
        Assert.Equal(IssueSeverity.Info, issues[^1].Severity);
        Assert.Contains("210", issues[^1].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_AddedRule_RunsAfterTheBuiltInOnes()
    {
        var rule = new NoDescriptionRule();
        var validator = new OntologyValidator([rule]);

        var issues = validator.Validate(OntologySerializer.Read("classes:\n  A: {}\n").Document!);

        Assert.Same(rule, validator.Rules[^1]);
        Assert.Equal("X0001", Assert.Single(issues).Code);
    }

    private static string ValuesOf(string slots, string definitions, string column = "Title") =>
        $"classes:\n  T:\n    slots: [{slots}]\n    annotations: {{ neurail.source: db, neurail.table: t, neurail.values_of: {column} }}\nslots:\n{definitions}";

    [Fact]
    public void Validate_HrFixture_HasNoIssues() =>
        Assert.Empty(OntologyValidator.Default.Check(NeuRail.TestKit.Fixtures.ReadOntology("hr.ontology.yaml"), OntologyFormat.Yaml).Issues);

    [Theory]
    [InlineData("\"\"")]
    [InlineData("\"   \"")]
    [InlineData("\"a\\nb\"")]
    [InlineData("\"a\\u2028b\"")]
    [InlineData("1234567890123456789012345678901234567890123456789012345678901x")]
    public void Check_TitleEmptyLongOrMultiline_IsAnError(string title)
    {
        var issue = Single($"slots:\n  a:\n    title: {title}\n", IssueCodes.OntologyTitleInvalid);

        Assert.Equal(("slots.a.title", IssueSeverity.Error), (issue.Path, issue.Severity));
        Assert.DoesNotContain('\n', issue.Message);
    }

    [Theory]
    [InlineData("\"\"")]
    [InlineData("\"a\\nb\"")]
    public void Check_SlotAliasNotAName_FCH7110(string alias) =>
        Assert.Equal("slots.a.aliases[0]", Single($"slots:\n  a: {{ aliases: [{alias}] }}\n", IssueCodes.OntologyInvalidName).Path);

    [Fact]
    public void Check_SlotAliasListedTwiceOrTakenByAnotherDetail_Warns()
    {
        Assert.Equal("slots.a.aliases[1]", Single("slots:\n  a: { aliases: [x, X] }\n", IssueCodes.OntologyRepeatedItem).Path);
        Assert.Equal("slots.b.aliases[0]", Single("classes:\n  T: { slots: [a, b] }\n  U: { slots: [a, b] }\nslots:\n  a: { aliases: [x] }\n  b: { aliases: [X] }\n", IssueCodes.OntologyAliasReused).Path);
        Assert.Contains("name of another", Single("classes:\n  T: { slots: [a, b] }\nslots:\n  a: {}\n  b: { aliases: [A] }\n", IssueCodes.OntologyAliasReused).Message, StringComparison.Ordinal);
        Assert.Empty(OntologyValidator.Default.Validate(OntologySerializer.Read("classes:\n  T: { slots: [a] }\n  U: { slots: [b] }\nslots:\n  a: { aliases: [x] }\n  b: { aliases: [x] }\n").Document!));
    }

    [Fact]
    public void Check_ValuesOfWithoutSourceOrTable_IsAnError() =>
        Assert.Equal("classes.T.annotations.neurail.values_of", Single("classes:\n  T:\n    slots: [a]\n    annotations: { neurail.source: db, neurail.values_of: a }\nslots:\n  a: { identifier: true }\n", IssueCodes.OntologyValuesOfWithoutTable).Path);

    [Theory]
    [InlineData("a, b", "  a: { identifier: true, annotations: { neurail.column: Title } }\n  b: {}\n", "Title", "has 2 details and links")]
    [InlineData("a", "  a: { range: T, identifier: true, annotations: { neurail.column: Title } }\n", "Title", "has the link a")]
    [InlineData("a", "  a: { annotations: { neurail.column: Title } }\n", "Title", "isn't the identifier")]
    [InlineData("a", "  a: { identifier: true }\n", "Title", "reads a")]
    [InlineData("a", "  a: { identifier: true }\n", "\"\"", "doesn't name one")]
    public void Check_ValuesOfWithTwoDetailsALinkOrNoIdentifier_IsAnError(string slots, string definitions, string column, string expected)
    {
        var issue = Single(ValuesOf(slots, definitions, column), IssueCodes.OntologyValuesOfShape);

        Assert.Contains(expected, issue.Message, StringComparison.Ordinal);
        Assert.Equal(IssueSeverity.Error, issue.Severity);
        Assert.NotNull(issue.Recommendation);
    }

    [Fact]
    public void Check_ValuesOfALongColumn_IsShortenedInTheMessage()
    {
        var issue = Single(ValuesOf("a", "  a: { identifier: true }\n", new string('x', 5_000)), IssueCodes.OntologyValuesOfShape);

        Assert.True(issue.Message.Length < 200, issue.Message);
        Assert.True(issue.Recommendation!.Length < 200, issue.Recommendation);
    }

    [Fact]
    public void Check_ValuesOfColumnInAnotherCase_IsFine() =>
        Assert.Empty(OntologyValidator.Default.Validate(OntologySerializer.Read(ValuesOf("a", "  a: { identifier: true, annotations: { neurail.column: TITLE } }\n")).Document!));

    private sealed class NoDescriptionRule : IOntologyRule
    {
        public IEnumerable<ValidationIssue> Check(OntologyDocument document, OntologyValidationContext context) =>
            document.Classes.Where(pair => pair.Value.Description is null).Select(pair => ValidationIssue.Warning("X0001", $"{pair.Key} has no description.").AtPath($"classes.{pair.Key}"));
    }
}
