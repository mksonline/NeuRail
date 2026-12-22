using NeuRail.Core.Ontology;
using NeuRail.TestKit;
using NeuRail.TestKit.Ontology;

namespace NeuRail.Web.Client.Tests.Ontologies;

/// <summary>Small ontologies for the editor tests: a confirmed one and the suggestion it was taken from.</summary>
internal static class OntologySamples
{
    /// <summary>Customer and Invoice, both confirmed, with the customer's email changed to confidential.</summary>
    public const string Billing = """
        id: https://neurail.local/onto/Billing
        name: Billing
        imports:
          - linkml:types
        classes:
          Customer:
            slots: [id, name, email]
            annotations:
              neurail.source: invoices
              neurail.table: customers
          Invoice:
            slots: [invoice_id, amount]
            annotations:
              neurail.source: invoices
              neurail.table: invoices
        slots:
          id:
            identifier: true
            range: integer
          name: {}
          email:
            annotations:
              neurail.sensitivity: confidential
          invoice_id:
            identifier: true
            range: integer
            annotations:
              neurail.column: id
          amount:
            range: decimal

        """;

    /// <summary>What NeuRail drafted: the same things as drafts, with the email as an ordinary detail and a description on Customer.</summary>
    public const string Suggested = """
        id: https://neurail.local/onto/Billing
        name: Billing
        imports:
          - linkml:types
        classes:
          Customer:
            description: Drafted from customers.
            slots: [id, name, email]
            annotations:
              neurail.source: invoices
              neurail.table: customers
              neurail.status: draft
          Invoice:
            slots: [invoice_id, amount]
            annotations:
              neurail.source: invoices
              neurail.table: invoices
              neurail.status: draft
        slots:
          id:
            identifier: true
            range: integer
          name: {}
          email: {}
          invoice_id:
            identifier: true
            range: integer
            annotations:
              neurail.column: id
          amount:
            range: decimal

        """;

    /// <summary>The M11.2c demo's draft: a customer master table with a cryptic name and invoices that hold its key.</summary>
    public const string Map = """
        id: https://neurail.local/onto/Sales
        name: Sales
        classes:
          CustMstr:
            slots: [id, name, email]
            annotations:
              neurail.source: Sales
              neurail.table: cust_mstr
              neurail.status: draft
          Invoice:
            slots: [invoice_id, customer_id, amount]
            annotations:
              neurail.source: Sales
              neurail.table: invoices
              neurail.status: draft
        slots:
          id:
            identifier: true
            range: integer
          name: {}
          email: {}
          invoice_id:
            identifier: true
            range: integer
            annotations:
              neurail.column: id
          customer_id:
            range: integer
          amount:
            range: decimal

        """;

    /// <summary>The people table as NeuRail drafts it: one thing, no ID, no link, nothing confirmed.</summary>
    public const string FreshHr = """
        name: hr
        classes:
          Employee:
            slots: [EmpID, FirstName, LastName, Designation, Salary, MgrID]
            annotations: { neurail.source: hr-db, neurail.table: Employees, neurail.status: draft }
        slots:
          EmpID: { range: integer }
          FirstName: {}
          LastName: {}
          Designation: {}
          Salary: { range: decimal }
          MgrID: { range: integer }

        """;

    /// <summary>The people example (<c>hr.ontology.yaml</c>): an employee who reports to an employee, and designations made from a column.</summary>
    public static string HrYaml { get; } = Fixtures.ReadOntology("hr.ontology.yaml");

    /// <summary>The people example, read.</summary>
    public static OntologyDocument Hr { get; } = OntologySerializer.Read(HrYaml).Document!;

    /// <summary>A large ontology over five sources.</summary>
    /// <param name="things">How many things.</param>
    /// <param name="links">How many links.</param>
    /// <returns>The document.</returns>
    public static OntologyDocument Big(int things, int links) => BigOntology.Document(things, links);
}
