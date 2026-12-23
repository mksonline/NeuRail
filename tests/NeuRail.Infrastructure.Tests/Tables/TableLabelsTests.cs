using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.Services;
using NeuRail.Infrastructure.Descriptions;
using NeuRail.Infrastructure.Tables;

namespace NeuRail.Infrastructure.Tests.Tables;

/// <summary>A label counts for the table it is about, and for no other that shares its name (R6.4).</summary>
public sealed class TableLabelsTests
{
    [Theory]
    [InlineData("SELECT TRIM('.' FROM email) AS e FROM customers", true)]
    [InlineData("SELECT phone AS p FROM phone", true)]
    [InlineData("SELECT CASE WHEN id IS DISTINCT FROM salary THEN 1 END AS a FROM people", true)]
    [InlineData("SELECT id AS a FROM phone", false)]
    [InlineData("SELECT a.id AS a FROM orders a JOIN phone ON a.id = b", false)]
    public void Apply_AQueryOnATableNobodyDescribed_GoesByItsColumnsNames(string sql, bool isMasked)
    {
        var table = new Table("q", [new TableColumn("x", ColumnType.Text)], [["1"]]);
        var tokens = new SqlServerQueryDialect().Analyze(sql).Tokens;

        var labelled = TableLabels.Apply(new DataTableQuery { Sql = sql }, new TableRead(table, "db", null, tokens, null), SharedTags.None);

        Assert.Equal(isMasked, labelled.Columns[0].Sensitivity == Sensitivity.Confidential);
    }

    [Theory]
    [InlineData("hr.pay", false)]
    [InlineData("sales.pay", true)]
    public void Apply_AnotherSchemaStatesTheColumn_KeepsTheHintFromTheValues(string named, bool isMasked)
    {
        var document = OntologySerializer.Read("""
            id: https://neurail.local/onto/pay
            name: Pay
            classes:
              Hr:
                slots: [hr_contact]
                annotations: { neurail.source: db, neurail.table: hr.pay, neurail.status: confirmed }
              Sales:
                slots: [sales_contact]
                annotations: { neurail.source: db, neurail.table: sales.pay, neurail.status: confirmed }
            slots:
              hr_contact: { range: string, annotations: { neurail.column: contact, neurail.sensitivity: internal } }
              sales_contact: { range: string, annotations: { neurail.column: contact } }
            """, OntologyFormat.Yaml).Document!;
        var table = new Table("pay", [new TableColumn("contact", ColumnType.Text)], [["ana@example.com"], ["bo@example.com"], ["cy@example.com"]]);

        var labelled = TableLabels.Apply(new DataTableQuery { Table = named }, new TableRead(table, "db", named, null, document), SharedTags.None);

        Assert.Equal(isMasked, labelled.Columns[0].Sensitivity == Sensitivity.Confidential);
    }
}
