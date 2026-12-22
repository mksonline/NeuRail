using NeuRail.Core.Ontology;
using NeuRail.Core.Validation;

namespace NeuRail.Core.Tests.Ontology;

/// <summary>QueryGuard's ontology check (R2.24): confirmed things, details and links only (FCH7407, FCH7408).</summary>
public sealed class OntologyQueryRuleTests
{
    private static readonly SqliteQueryDialect Sqlite = new();

    private static readonly OntologyDocument Invoices = OntologySerializer.Read(NeuRail.TestKit.Fixtures.ReadOntology("invoices.ontology.yaml")).Document!;

    private static IReadOnlyList<ValidationIssue> Check(string query, OntologyDocument? document = null, string? source = "invoices") =>
        QueryGuard.Check(query, Sqlite, new QueryGuardOptions { RowsCapped = true, Rules = [new OntologyQueryRule(document ?? Invoices, source)] });

    [Theory]
    [InlineData("SELECT name, email FROM customers")]
    [InlineData("SELECT c.name, sum(i.amount) AS total FROM invoices AS i JOIN customers c ON c.id = i.customer_id GROUP BY c.name ORDER BY total DESC")]
    [InlineData("SELECT \"name\" FROM \"main\".\"customers\" WHERE id = @p1")]
    [InlineData("WITH big AS (SELECT customer_id, amount FROM invoices WHERE amount > 100) SELECT big.amount FROM big")]
    [InlineData("WITH t(a, b) AS (SELECT id, amount FROM invoices) SELECT a, b FROM t")]
    [InlineData("SELECT count(*) FROM invoices WHERE issued >= @p1 AND issued < @p2")]
    [InlineData("SELECT CAST(amount AS DECIMAL(10, 2)) AS money FROM invoices")]
    [InlineData("SELECT name FROM customers WHERE id IN (SELECT customer_id FROM invoices)")]
    [InlineData("SELECT strftime('%Y', issued) AS y, CURRENT_DATE FROM invoices")]
    [InlineData("SELECT invoices.amount FROM invoices")]
    [InlineData("SELECT amount * 2, id FROM invoices")]
    [InlineData("WITH totals AS (SELECT customer_id, sum(amount) AS total FROM invoices GROUP BY customer_id) SELECT customer_id, total FROM totals ORDER BY total DESC")]
    [InlineData("SELECT d.total FROM (SELECT sum(amount) AS total FROM invoices) AS d")]
    [InlineData("SELECT c.name, d.total FROM customers c JOIN (SELECT customer_id, sum(amount) AS total FROM invoices GROUP BY customer_id) d ON d.customer_id = c.id")]
    [InlineData("SELECT name FROM customers c WHERE EXISTS (SELECT 1 FROM invoices i WHERE i.customer_id = c.id) ORDER BY name")]
    [InlineData("SELECT amount FROM invoices ORDER BY amount DESC LIMIT 5")]
    [InlineData("SELECT sum(amount) OVER (ORDER BY issued ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW) AS running FROM invoices")]
    [InlineData("SELECT name FROM customers ORDER BY name NULLS FIRST")]
    [InlineData("SELECT amount FROM invoices ORDER BY amount, issued DESC")]
    [InlineData("SELECT name FROM customers ORDER BY lower(name)")]
    [InlineData("SELECT CONVERT(date, issued) AS day FROM invoices")]
    [InlineData("SELECT name FROM customers WITH (NOLOCK)")]
    [InlineData("SELECT d.total, i.amount FROM (SELECT sum(amount) AS total FROM invoices) d, invoices i")]
    [InlineData("SELECT d.a FROM (SELECT amount FROM invoices) AS d(a)")]
    public void Check_InsideTheConfirmedOntology_Passes(string query) =>
        Assert.DoesNotContain(Check(query), issue => issue.Severity == IssueSeverity.Error);

    [Theory]
    [InlineData("SELECT payment_id FROM payments")]
    [InlineData("SELECT * FROM audit_log")]
    [InlineData("SELECT name FROM customers, refunds")]
    [InlineData("SELECT a FROM (SELECT id AS a FROM secrets) s")]
    public void Check_TableNotAConfirmedThing_FCH7407(string query)
    {
        var issue = Assert.Single(Check(query), issue => issue.Severity == IssueSeverity.Error);

        Assert.Equal(IssueCodes.QueryOutsideOntology, issue.Code);
        Assert.Equal(IssueSeverity.Error, issue.Severity);
    }

    [Theory]
    [InlineData("SELECT phone FROM customers")]
    [InlineData("SELECT c.phone FROM customers c")]
    [InlineData("SELECT x.y FROM customers")]
    [InlineData("SELECT date, text FROM customers")]
    [InlineData("SELECT max(date) FROM customers")]
    [InlineData("SELECT date.phone FROM customers date")]
    public void Check_ColumnNotAConfirmedDetail_FCH7407(string query) =>
        Assert.Equal(IssueCodes.QueryOutsideOntology, Assert.Single(Check(query)).Code);

    // Ways around the confirmed-only rule found in the M11.2b security review: a name given with AS, a table alias or a
    // CTE must never approve a real column or table, and a table the reader can't place is refused.
    [Theory]
    [InlineData("SELECT phone AS phone FROM customers")]
    [InlineData("SELECT phone FROM customers phone")]
    [InlineData("SELECT name AS phone FROM customers WHERE phone = 'x'")]
    [InlineData("SELECT name AS phone FROM customers ORDER BY phone + 0")]
    [InlineData("SELECT name, (SELECT 1 AS phone) FROM customers ORDER BY phone")]
    [InlineData("SELECT amount FROM customers WHERE EXISTS (SELECT 1 FROM invoices)")]
    [InlineData("SELECT c.amount FROM customers c, (SELECT 1 AS k FROM invoices c) d")]
    [InlineData("WITH big AS (SELECT amount FROM invoices) SELECT (SELECT phone FROM big) FROM customers")]
    [InlineData("SELECT payment_id FROM payments WHERE EXISTS (WITH payments AS (SELECT 1) SELECT 1)")]
    [InlineData("WITH a AS (SELECT payment_id FROM payments), payments AS (SELECT 1 AS x) SELECT x FROM payments")]
    [InlineData("SELECT phone AS phone, 1 AS payments FROM (payments)")]
    [InlineData("SELECT payment_id FROM 'payments'")]
    [InlineData("SELECT k FROM (SELECT 1 AS k)")]
    [InlineData("SELECT main.customers.phone FROM main.customers")]
    [InlineData("SELECT name AS total FROM customers ORDER BY lower(total)")]
    [InlineData("SELECT 'customers'.'phone' AS name FROM customers")]
    [InlineData("SELECT c.'phone' FROM customers c")]
    [InlineData("SELECT 'customers' . phone FROM customers")]
    public void Check_BypassAttempt_FCH7407(string query) =>
        Assert.Contains(Check(query), issue => issue.Code == IssueCodes.QueryOutsideOntology && issue.Severity == IssueSeverity.Error);

    [Theory]
    [InlineData("SELECT * FROM customers")]
    [InlineData("SELECT c.* FROM customers c")]
    [InlineData("SELECT name, * FROM customers")]
    [InlineData("SELECT DISTINCT * FROM customers")]
    public void Check_EveryColumn_FCH7407(string query) =>
        Assert.Equal(IssueCodes.QueryOutsideOntology, Assert.Single(Check(query), issue => issue.Severity == IssueSeverity.Error).Code);

    [Fact]
    public void Check_DraftDetail_FCH7407()
    {
        var draft = Invoices with { Slots = Invoices.Slots.SetItem("email", Invoices.Slots["email"].WithAnnotation(OntologyAnnotations.Status, OntologyAnnotations.Draft)) };

        Assert.Equal(IssueCodes.QueryOutsideOntology, Assert.Single(Check("SELECT email FROM customers", draft)).Code);
    }

    [Fact]
    public void Check_OtherSource_FCH7407()
    {
        Assert.Equal(IssueCodes.QueryOutsideOntology, Assert.Single(Check("SELECT name FROM customers", source: "warehouse")).Code);
        Assert.Empty(Check("SELECT name FROM customers", source: null));
    }

    [Fact]
    public void Check_JoinWithoutAConfirmedLink_FCH7408()
    {
        var unconfirmed = Invoices with { Slots = Invoices.Slots.SetItem("customer", Invoices.Slots["customer"].WithAnnotation(OntologyAnnotations.Status, OntologyAnnotations.Draft)) };

        var issue = Assert.Single(Check("SELECT c.name, i.amount FROM invoices i JOIN customers c ON c.id = i.id", unconfirmed), issue => issue.Severity == IssueSeverity.Error);

        Assert.Equal(IssueCodes.QueryUnconfirmedLink, issue.Code);
        Assert.Contains("Customer", issue.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Check_SchemaQualifiedThings_MatchWithOrWithoutTheSchema()
    {
        var sales = OntologySerializer.Read(NeuRail.TestKit.Fixtures.ReadOntology("sales.ontology.yaml")).Document!;

        Assert.Empty(Check("SELECT cust_no, name FROM cust_mstr", sales, "sales-db"));
        Assert.Empty(Check("SELECT cust_no FROM dbo.cust_mstr", sales, "sales-db"));
        Assert.Equal(IssueCodes.QueryOutsideOntology, Assert.Single(Check("SELECT cust_no FROM other.cust_mstr", sales, "sales-db")).Code);
    }

    [Theory]
    [InlineData("SELECT c.name, i.amount FROM invoices i JOIN customers c ON c.id = i.customer_id", null)]
    [InlineData("SELECT payment_id FROM payments", "FCH7407 The query reads payments, which isn't a confirmed thing of the ontology.")]
    [InlineData("SELECT phone FROM customers", "FCH7407 The query reads the column phone, which isn't a confirmed detail or link of the ontology.")]
    [InlineData("SELECT * FROM invoices", "FCH7407 The query reads every column (*), including ones the ontology hasn't confirmed.")]
    [InlineData("SELECT c.phone FROM invoices i JOIN customers c ON c.id = i.customer_id", "FCH7407 The query reads the column c.phone, which isn't a confirmed detail or link of the ontology.")]
    public void Check_InvoicesFixture_GivesTheSameIssuesAsBefore(string query, string? expected) =>
        Assert.Equal(expected, Check(query).Where(issue => issue.Severity == IssueSeverity.Error).Select(issue => $"{issue.Code} {issue.Message}").SingleOrDefault());

    [Fact]
    public void Check_GuardErrorFirst_RuleDoesNotRun() =>
        Assert.Equal(IssueCodes.QueryNotARead, Assert.Single(Check("DELETE FROM payments")).Code);

    [Theory]
    [InlineData("jan.2026.csv", "feb.2026.csv")]
    [InlineData("2025/sales.csv", "2026/sales.csv")]
    [InlineData("a.xlsx#Q1.Sales", "b.xlsx#Q1.Sales")]
    public void ConfirmedColumns_FilesThatEndAlike_MatchTheWholeName(string confirmed, string other)
    {
        var customer = Invoices.Classes["Customer"]
            .WithAnnotation(OntologyAnnotations.Source, "$store:Data")
            .WithAnnotation(OntologyAnnotations.Table, confirmed);
        var rule = new OntologyQueryRule(Invoices with { Classes = Invoices.Classes.SetItem("Customer", customer) }, "$store:Data");

        Assert.Equal(["id", "name", "email"], rule.ConfirmedColumns(confirmed.ToUpperInvariant()));
        Assert.Null(rule.ConfirmedColumns(other));
    }

    [Fact]
    public void ConfirmedColumns_ConfirmedThing_ListsItsConfirmedColumnsInOrder()
    {
        var rule = new OntologyQueryRule(Invoices, "invoices");

        Assert.Equal(["id", "name", "email"], rule.ConfirmedColumns("customers"));
        Assert.Equal(["id", "customer_id", "amount", "issued"], rule.ConfirmedColumns("main.invoices"));
        Assert.Null(rule.ConfirmedColumns("payments"));
    }

    private static readonly OntologyDocument Hr = OntologySerializer.Read(NeuRail.TestKit.Fixtures.ReadOntology("hr.ontology.yaml")).Document!;

    private static OntologyDocument HrWith(string slot, string annotation, string? value) =>
        Hr with { Slots = Hr.Slots.SetItem(slot, Hr.Slots[slot].WithAnnotation(annotation, value)) };

    private static OntologyDocument HrWithClass(string thing, string annotation, string? value) =>
        Hr with { Classes = Hr.Classes.SetItem(thing, Hr.Classes[thing].WithAnnotation(annotation, value)) };

    private static ValidationIssue? Refusal(string query, OntologyDocument document) =>
        Check(query, document, "hr-db").SingleOrDefault(issue => issue.Severity == IssueSeverity.Error);

    [Fact]
    public void ConfirmedColumns_TwoThingsOnATable_GivesTheirColumnsTogether()
    {
        var rule = new OntologyQueryRule(HrWith("designation", OntologyAnnotations.Status, OntologyAnnotations.Draft), "hr-db");

        Assert.Equal(["EmpID", "FirstName", "LastName", "Salary", "MgrID", "Designation"], rule.ConfirmedColumns("employees"));
        Assert.Equal(["EmpID", "FirstName", "LastName", "Salary", "Designation", "MgrID"], new OntologyQueryRule(Hr, "hr-db").ConfirmedColumns("main.Employees"));
    }

    [Fact]
    public void ReadOf_RowThing_GivesItsColumnsOnly()
    {
        var read = new OntologyQueryRule(HrWith("designation", OntologyAnnotations.Status, OntologyAnnotations.Draft), "hr-db").ReadOf("Employees", "Employee")!;

        Assert.Equal(["EmpID", "FirstName", "LastName", "Salary", "MgrID"], read.Columns);
        Assert.False(read.Distinct);
    }

    [Fact]
    public void ReadOf_ThingMadeFromAColumn_IsDistinct()
    {
        var read = new OntologyQueryRule(Hr, "HR-DB").ReadOf("dbo.employees", "Designation")!;

        Assert.Equal(["Designation"], read.Columns);
        Assert.True(read.Distinct);
    }

    [Fact]
    public void ReadOf_ColumnThingWithMoreDetails_GivesItsColumnOnly()
    {
        // A document with errors can be saved: whatever else it lists, a thing made from a column is that column.
        var wide = Hr with { Classes = Hr.Classes.SetItem("Designation", Hr.Classes["Designation"] with { Slots = ["designation_name", "salary"] }) };
        var wrong = Hr with { Classes = Hr.Classes.SetItem("Designation", Hr.Classes["Designation"] with { Slots = ["salary"] }) };

        Assert.Equal(["Designation"], new OntologyQueryRule(wide, "hr-db").ReadOf("Employees", "Designation")!.Columns);
        Assert.Empty(new OntologyQueryRule(wrong, "hr-db").ReadOf("Employees", "Designation")!.Columns);
    }

    [Fact]
    public void ReadOf_DraftOrUnknownThing_IsNull()
    {
        var draft = new OntologyQueryRule(HrWithClass("Designation", OntologyAnnotations.Status, OntologyAnnotations.Draft), "hr-db");

        Assert.Null(draft.ReadOf("Employees", "Designation"));
        Assert.Null(draft.ReadOf("Employees", "Nobody"));
        Assert.Null(draft.ReadOf("Payroll", "Employee"));
        Assert.Null(new OntologyQueryRule(Hr, "other").ReadOf("Employees", "Employee"));
        Assert.Null(new OntologyQueryRule(HrWithClass("Employee", OntologyAnnotations.Table, null), "hr-db").ReadOf("Employees", "Employee"));
    }

    [Theory]
    [InlineData("SELECT Designation FROM Employees")]
    [InlineData("SELECT e.Designation, e.FirstName FROM Employees e")]
    public void Check_ColumnOfTheSecondThing_Passes(string query) =>
        Assert.Null(Refusal(query, HrWith("designation", OntologyAnnotations.Status, OntologyAnnotations.Draft)));

    [Fact]
    public void Check_TwoThingsOneDraft_OnlyTheConfirmedColumns()
    {
        var draft = HrWithClass("Designation", OntologyAnnotations.Status, OntologyAnnotations.Draft);
        draft = draft with { Slots = draft.Slots.SetItem("designation", draft.Slots["designation"].WithAnnotation(OntologyAnnotations.Status, OntologyAnnotations.Draft)) };

        Assert.Null(Refusal("SELECT FirstName FROM Employees", draft));
        Assert.Equal(IssueCodes.QueryOutsideOntology, Refusal("SELECT Designation FROM Employees", draft)!.Code);
        Assert.Equal(IssueCodes.QueryOutsideOntology, Refusal("SELECT e.Designation FROM Employees e", draft)!.Code);
    }

    [Fact]
    public void Check_SchemaQualifiedTable_FindsEveryThingOnIt()
    {
        var sales = OntologySerializer.Read(OntologySerializer.Write(Hr, OntologyFormat.Yaml).Replace("neurail.table: Employees", "neurail.table: dbo.Employees", StringComparison.Ordinal)).Document!;
        var draftLink = sales with { Slots = sales.Slots.SetItem("designation", sales.Slots["designation"].WithAnnotation(OntologyAnnotations.Status, OntologyAnnotations.Draft)) };

        Assert.Equal("dbo.Employees", sales.Classes["Designation"].Annotation(OntologyAnnotations.Table));
        Assert.Null(Refusal("SELECT FirstName, Designation FROM dbo.Employees", draftLink));
        Assert.Null(Refusal("SELECT FirstName, Designation FROM Employees", draftLink));
        Assert.Equal(IssueCodes.QueryOutsideOntology, Refusal("SELECT FirstName FROM old.Employees", draftLink)!.Code);
    }

    [Fact]
    public void Check_SameTableNameInTwoSchemas_NeverReadsThemAsOne()
    {
        // A query that says only Employees doesn't say which table it reads, so it gets neither's columns.
        var twoSchemas = OntologySerializer.Read("""
            classes:
              Now:
                slots: [name]
                annotations: { neurail.source: db, neurail.table: dbo.Employees, neurail.status: confirmed }
              Before:
                slots: [pay]
                annotations: { neurail.source: db, neurail.table: old.Employees, neurail.status: confirmed }
            slots:
              name: {}
              pay: {}
            """.ReplaceLineEndings("\n")).Document!;
        var rule = new OntologyQueryRule(twoSchemas, "db");

        Assert.Null(rule.ConfirmedColumns("Employees"));
        Assert.Equal(["name"], rule.ConfirmedColumns("dbo.Employees"));
        Assert.Equal(["pay"], rule.ConfirmedColumns("old.Employees"));
        Assert.Contains(Check("SELECT pay FROM Employees", twoSchemas, "db"), issue => issue.Code == IssueCodes.QueryOutsideOntology);
        Assert.Contains(Check("SELECT pay FROM dbo.Employees", twoSchemas, "db"), issue => issue.Code == IssueCodes.QueryOutsideOntology);
    }

    [Theory]
    [InlineData("SELECT e.FirstName, m.FirstName FROM Employees e JOIN Employees m ON e.MgrID = m.EmpID")]
    [InlineData("SELECT e.FirstName, m.FirstName FROM Employees m JOIN Employees e ON m.EmpID = e.MgrID")]
    [InlineData("SELECT e.FirstName FROM Employees e, main.Employees m WHERE e.MgrID = m.EmpID")]
    public void Check_SelfJoinWithAConfirmedLink_Passes(string query) => Assert.Null(Refusal(query, Hr));

    [Theory]
    [InlineData("SELECT e.FirstName FROM Employees e JOIN Employees m ON e.LastName = m.LastName")]
    [InlineData("SELECT e.FirstName FROM Employees e, Employees m WHERE e.LastName = m.LastName")]
    [InlineData("SELECT e.FirstName FROM Employees e LEFT JOIN main.employees AS m ON e.LastName = m.LastName")]
    [InlineData("SELECT x.FirstName FROM (SELECT e.FirstName FROM Employees e JOIN Employees m ON e.LastName = m.LastName) x")]
    public void Check_SelfJoinWithoutALink_IsRefused(string query)
    {
        // The link to Designation is still confirmed: it doesn't connect two employees.
        var issue = Refusal(query, Hr with { Classes = Hr.Classes.SetItem("Employee", Hr.Classes["Employee"] with { Slots = ["emp_id", "first_name", "last_name", "designation"] }) })!;

        Assert.Equal(IssueCodes.QueryUnconfirmedLink, issue.Code);
        Assert.Equal("The query joins Employees to itself, but no confirmed link connects Employee to itself.", issue.Message);
        Assert.Contains("Draw and confirm", issue.Recommendation, StringComparison.Ordinal);
    }

    [Fact]
    public void Check_SelfJoinWithADraftLink_IsRefused() =>
        Assert.Equal(
            IssueCodes.QueryUnconfirmedLink,
            Refusal("SELECT e.FirstName FROM Employees e JOIN Employees m ON e.LastName = m.LastName", HrWith("manager", OntologyAnnotations.Status, OntologyAnnotations.Draft))!.Code);

    [Theory]
    [InlineData("SELECT FirstName FROM Employees WHERE EmpID IN (SELECT MgrID FROM Employees)")]
    [InlineData("SELECT FirstName FROM Employees e WHERE EXISTS (SELECT 1 FROM Employees m WHERE m.MgrID = e.EmpID)")]
    [InlineData("WITH bosses AS (SELECT MgrID FROM Employees) SELECT e.FirstName FROM Employees e JOIN bosses b ON b.MgrID = e.EmpID")]
    [InlineData("SELECT FirstName FROM Employees UNION SELECT LastName FROM Employees")]
    public void Check_SameTableInASubqueryOrCte_PassesAsBefore(string query)
    {
        var noLink = Hr with
        {
            Classes = Hr.Classes.SetItem("Employee", Hr.Classes["Employee"] with { Slots = ["emp_id", "first_name", "last_name", "boss_id"] }),
            Slots = Hr.Slots.SetItem("boss_id", new OntologySlot().WithAnnotation(OntologyAnnotations.Column, "MgrID")),
        };

        Assert.Null(Refusal(query, noLink));
    }

    [Fact]
    public void Check_AnotherTableJoinedThroughAColumnThing_NeedsThatLink()
    {
        var offers = OntologySerializer.Read("""
            classes:
              Offer:
                slots: [title]
                annotations: { neurail.source: hr-db, neurail.table: Offers, neurail.status: confirmed }
            slots:
              title: { range: Designation, annotations: { neurail.column: Title, neurail.status: confirmed } }
            """.ReplaceLineEndings("\n")).Document!;
        var linked = Hr with { Classes = Hr.Classes.SetItem("Offer", offers.Classes["Offer"]), Slots = Hr.Slots.SetItem("title", offers.Slots["title"]) };
        var unlinked = linked with { Slots = linked.Slots.SetItem("title", offers.Slots["title"] with { Range = null }) };
        const string query = "SELECT o.Title, e.FirstName FROM Offers o JOIN Employees e ON e.Designation = o.Title";

        Assert.Null(Refusal(query, linked));
        Assert.Equal("The query joins Offer and Employee, but no confirmed link connects them.", Refusal(query, unlinked)!.Message);
    }
}
