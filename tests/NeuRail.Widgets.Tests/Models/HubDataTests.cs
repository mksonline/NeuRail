using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.TestKit;
using NeuRail.Widgets.Models;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Tests.Models;

/// <summary>
/// A Hub's agent over tables (spec §5.6, R10.10): the context pack, reads per source on confirmed things only, masked
/// values and the trace. These were Chat's tests; the Hub's Answer reads as Chat did.
/// </summary>
public sealed class HubDataTests
{
    private const string Email = "ana@example.com";

    private static readonly OntologyDocument Invoices = OntologySerializer.Read(Fixtures.ReadOntology("invoices.ontology.yaml")).Document!;

    private static readonly TableSource Customers = new("invoices", "customers", "Sales");

    private static readonly TableSource InvoiceTable = new("invoices", "invoices", "Sales");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Execute_TablesAndOntology_ReadsTheTouchedThingsMaskedAndSendsThePack()
    {
        var model = new RecordingChatClient();
        var source = new FakeTables();
        var harness = Harness(model, source)
            .WithInput(w => w.Tables, Customers)
            .WithInput(w => w.Tables, InvoiceTable)
            .WithInput(w => w.Blueprint, Invoices)
            .WithInput(w => w.Brief, "Total invoiced per customer?");

        await harness.RunAsync(Token);

        Assert.Equal(["customers", "invoices"], source.Queries.Select(query => query.Table));
        Assert.All(source.Queries, query => Assert.Equal("Sales", query.Ontology));
        Assert.All(source.Queries, query => Assert.Equal(HubAnswers.MaxDataRows, query.MaxRows));
        var system = model.Messages.First().Text;
        Assert.Contains("Each Invoice customer → one Customer", system, StringComparison.Ordinal);
        Assert.Contains("Values shown as •••• are confidential", system, StringComparison.Ordinal);
        var prompt = model.Messages.Last().Text;
        Assert.Contains("<data thing=\"Customer\">", prompt, StringComparison.Ordinal);
        Assert.Contains("<data thing=\"Invoice\">", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain(Email, prompt, StringComparison.Ordinal);
        Assert.Contains(SensitivityHints.Mask, prompt, StringComparison.Ordinal);
        Assert.Equal(["before", HubAnswers.BeforeQuery, HubAnswers.BeforeQuery], harness.Context.Checkpoints);
        Assert.Equal(
            [TraceKind.Info, TraceKind.Query, TraceKind.Output, TraceKind.Query, TraceKind.Output, TraceKind.Decision, TraceKind.Decision, TraceKind.Decision, TraceKind.Step],
            harness.Traces.Select(trace => trace.Kind));

        // The last decision before the model's step: its totals are on offer (R10.17).
        Assert.StartsWith("The agent can ask NeuRail for totals over every row: one row per ", harness.Traces[^2].Message, StringComparison.Ordinal);
        Assert.Contains("- Customer: One customer we bill.", harness.Traces[0].Details!["pack"], StringComparison.Ordinal);
        Assert.Equal("SELECT id, name, email FROM customers (at most 200 rows, confirmed details only)", harness.Traces[1].Details!["query"]);
        Assert.DoesNotContain(harness.Traces, trace => trace.Details?.Values.Any(value => value.Contains(Email, StringComparison.Ordinal)) == true);
        Assert.Equal("OK", harness.Output(w => w.Answer)!.Text);
    }

    [Fact]
    public async Task Execute_TablesOnly_LoadsTheirOntologyByName()
    {
        var model = new RecordingChatClient();
        var source = new FakeTables();
        var harness = Harness(model, source, ontologies: new Ontologies(Invoices with { Name = "Sales" }))
            .WithInput(w => w.Tables, Customers)
            .WithInput(w => w.Brief, "list customers");

        await harness.RunAsync(Token);

        Assert.Equal("customers", Assert.Single(source.Queries).Table);
        Assert.DoesNotContain(harness.Traces, trace => trace.Message.StartsWith("Not read: Customer", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Execute_SourceNotLinked_ThingIsNotRead()
    {
        var source = new FakeTables();
        var harness = Harness(new RecordingChatClient(), source)
            .WithInput(w => w.Tables, new TableSource("crm", "customers", "Sales"))
            .WithInput(w => w.Blueprint, Invoices)
            .WithInput(w => w.Brief, "customers");

        await harness.RunAsync(Token);

        Assert.Empty(source.Queries);
        Assert.Contains(harness.Traces, trace => trace.Message == "Not read: Customer: its table customers in invoices isn't linked.");
    }

    // R9.1, the fix: customers is linked, invoices is on the same connection and is not. Nothing of invoices is read,
    // and the model is told nothing of it: no row, no column, no link to it.
    [Fact]
    public async Task Execute_OneTableOfTwoLinked_ReadsOnlyThatTable_AndSaysWhatIsMissing()
    {
        var model = new RecordingChatClient();
        var source = new FakeTables();
        var harness = Harness(model, source)
            .WithInput(w => w.Tables, Customers)
            .WithInput(w => w.Blueprint, Invoices)
            .WithInput(w => w.Brief, "Total invoiced per customer?");

        await harness.RunAsync(Token);

        Assert.Equal("customers", Assert.Single(source.Queries).Table);
        var sent = string.Join('\n', model.Messages.Select(message => message.Text));
        Assert.Contains("<data thing=\"Customer\">", sent, StringComparison.Ordinal);
        Assert.DoesNotContain("<data thing=\"Invoice\">", sent, StringComparison.Ordinal);
        Assert.DoesNotContain("- Invoice", sent, StringComparison.Ordinal);
        Assert.DoesNotContain("amount", sent, StringComparison.Ordinal);
        Assert.DoesNotContain("customer_id", sent, StringComparison.Ordinal);
        Assert.DoesNotContain("Links (join only on these)", sent, StringComparison.Ordinal);
        Assert.Equal("- Customer: One customer we bill. Details: id (identifier, integer), name, email (confidential: values masked). In invoices, customers.", harness.Traces[0].Details!["pack"].Split('\n')[1]);
        Assert.Contains(harness.Traces, trace => trace.Message == "Not read: Invoice: its table invoices in invoices isn't linked.");
        Assert.DoesNotContain(harness.Traces, trace => trace.Kind == TraceKind.Query && trace.Message.Contains("Invoice", StringComparison.Ordinal));
        Assert.Equal("OK\n\nNot everything was read:\n- Invoice: its table invoices in invoices isn't linked.", harness.Output(w => w.Answer)!.Text);
    }

    // The question names only what isn't linked: nothing is read, no model is asked, and the answer says which table to link.
    [Fact]
    public async Task Execute_OnlyUnlinkedThingsNamed_ReadsNothing_AndSaysWhy()
    {
        var model = new RecordingChatClient();
        var source = new FakeTables();
        var harness = Harness(model, source)
            .WithInput(w => w.Tables, Customers)
            .WithInput(w => w.Blueprint, Invoices)
            .WithInput(w => w.Brief, "sum of the invoices");

        await harness.RunAsync(Token);

        Assert.Empty(source.Queries);
        Assert.Empty(model.Messages);
        Assert.Equal($"{HubAnswers.NoSourceAnswer}\n\nNot everything was read:\n- Invoice: its table invoices in invoices isn't linked.", harness.Output(w => w.Answer)!.Text);
        Assert.Contains(harness.Traces, trace => trace.Message.StartsWith("The question touches nothing the Hub links", StringComparison.Ordinal));
    }

    // A question that names no thing looks at every linked one; what isn't linked is only in the trace.
    [Fact]
    public async Task Execute_NoThingNamed_ReadsTheLinkedTables_WithoutANote()
    {
        var source = new FakeTables();
        var harness = Harness(new RecordingChatClient(), source)
            .WithInput(w => w.Tables, Customers)
            .WithInput(w => w.Blueprint, Invoices)
            .WithInput(w => w.Brief, "what is the weather");

        await harness.RunAsync(Token);

        Assert.Equal("customers", Assert.Single(source.Queries).Table);
        Assert.Equal("OK", harness.Output(w => w.Answer)!.Text);
        Assert.Contains(harness.Traces, trace => trace.Message == "Not read: Invoice: its table invoices in invoices isn't linked.");
    }

    // Q3: a Data Table with a SELECT gives that statement's result, with its values, under its own ontology and floor.
    [Fact]
    public async Task Execute_ALinkedSelect_ReadsItsResultAndNothingElseOfTheDatabase()
    {
        var model = new RecordingChatClient();
        var source = new FakeTables();
        var select = new TableSource("invoices") { Query = new QueryText("SELECT name FROM customers WHERE id = @p1") { Parameters = new Dictionary<string, object?> { ["p1"] = 1m } }, Floor = Sensitivity.Internal };
        var harness = Harness(model, source)
            .WithInput(w => w.Tables, select)
            .WithInput(w => w.Tables, select with { Query = new QueryText("SELECT 2") })
            .WithInput(w => w.Brief, "who is customer 1?");

        await harness.RunAsync(Token);

        Assert.Equal(["SELECT name FROM customers WHERE id = @p1", "SELECT 2"], source.Queries.Select(query => query.Sql));
        var read = source.Queries[0];
        Assert.Equal(("invoices", null, null, null), (read.Connection.Name, read.Table, read.Thing, read.Ontology));
        Assert.Equal((1m, Sensitivity.Internal, HubAnswers.MaxDataRows), (read.Parameters["p1"], read.Floor, read.MaxRows));
        var prompt = model.Messages.Last().Text;
        Assert.Contains("<data thing=\"Query\">", prompt, StringComparison.Ordinal);
        Assert.Contains("<data thing=\"Query 2\">", prompt, StringComparison.Ordinal);
        Assert.Contains("Tables come in <data> tags", model.Messages.First().Text, StringComparison.Ordinal);
        Assert.Equal(["before", HubAnswers.BeforeQuery, HubAnswers.BeforeQuery], harness.Context.Checkpoints);
        Assert.Equal("OK", harness.Output(w => w.Answer)!.Text);
    }

    // A SELECT opens none of the things of its database, also under an ontology that has them.
    [Fact]
    public async Task Execute_ALinkedSelectUnderAnOntology_OpensNoThing()
    {
        var source = new FakeTables();
        var harness = Harness(new RecordingChatClient(), source)
            .WithInput(w => w.Tables, new TableSource("invoices", null, "Sales") { Query = new QueryText("SELECT name FROM customers") })
            .WithInput(w => w.Blueprint, Invoices)
            .WithInput(w => w.Brief, "list the customers");

        await harness.RunAsync(Token);

        var read = Assert.Single(source.Queries);
        Assert.Equal(("SELECT name FROM customers", "Sales", null), (read.Sql, read.Ontology, read.Table));
        Assert.EndsWith("- Customer: its table customers in invoices isn't linked.", harness.Output(w => w.Answer)!.Text, StringComparison.Ordinal);
    }

    // A Chat that has an ontology checks every read against it: a SELECT whose Data Table names none is no way around it.
    [Fact]
    public async Task Execute_ALinkedSelectThatNamesNoOntology_IsCheckedAgainstChats()
    {
        var source = new FakeTables();
        var harness = Harness(new RecordingChatClient(), source)
            .WithInput(w => w.Tables, new TableSource("invoices") { Query = new QueryText("SELECT name FROM customers") })
            .WithInput(w => w.Blueprint, Invoices)
            .WithInput(w => w.Brief, "list the customers");

        await harness.RunAsync(Token);

        var read = Assert.Single(source.Queries);
        Assert.Equal(("SELECT name FROM customers", Invoices.Name), (read.Sql, read.Ontology));
    }

    // R9.3: a read that reached its cap says so in the answer with both numbers, and the model is told too.
    [Fact]
    public async Task Execute_AReadThatWasCut_SaysBothNumbersInTheAnswer()
    {
        var model = new RecordingChatClient();
        var harness = Harness(model, new FakeTables { TotalRows = 5_000 })
            .WithInput(w => w.Tables, Customers)
            .WithInput(w => w.Blueprint, Invoices)
            .WithInput(w => w.Brief, "list customers");

        await harness.RunAsync(Token);

        Assert.Equal("OK\n\nNot everything was read:\n- Customer: only 1 of 5,000 rows were read.", harness.Output(w => w.Answer)!.Text);
        Assert.Contains("Customer · 1 of 5,000 rows", model.Messages.Last().Text, StringComparison.Ordinal);
        Assert.Contains(harness.Traces, trace => trace.Kind == TraceKind.Output && trace.Message == "Customer: 1 of 5,000 rows.");
    }

    [Fact]
    public void WithNotes_NoNotes_IsTheAnswer() => Assert.Equal("A", HubAnswers.WithNotes("A", []));

    [Fact]
    public async Task Execute_TablesWithoutAnOntology_FailsWithAHint()
    {
        var harness = Harness(new RecordingChatClient(), new FakeTables())
            .WithInput(w => w.Tables, new TableSource("invoices", "customers"))
            .WithInput(w => w.Brief, "customers");

        var failure = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains("none of them names an ontology", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_UnknownOntology_Fails()
    {
        var harness = Harness(new RecordingChatClient(), new FakeTables(), ontologies: new Ontologies())
            .WithInput(w => w.Tables, Customers)
            .WithInput(w => w.Brief, "customers");

        var failure = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains("no ontology named \"Sales\"", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_NothingToAnswerFrom_IsAnOrdinaryConversation()
    {
        // R10.10: without data the Hub is a conversation. Chat refused here; LLM Chat answered.
        var model = new RecordingChatClient();
        var harness = Harness(model, new FakeTables()).WithInput(w => w.Brief, "anything");

        await harness.RunAsync(Token);

        Assert.Equal("OK", harness.Output(w => w.Answer)!.Text);
        Assert.Equal((ChatRole.User, "anything"), (Assert.Single(model.Messages).Role, model.Messages[0].Text));
        Assert.Equal(TraceKind.Step, Assert.Single(harness.Traces).Kind);
    }

    [Fact]
    public async Task Execute_BlueprintWithoutTables_AnswersWithThePackAndReadsNothing()
    {
        var model = new RecordingChatClient();
        var source = new FakeTables();
        var harness = Harness(model, source).WithInput(w => w.Blueprint, Invoices).WithInput(w => w.Brief, "What is an invoice?");

        await harness.RunAsync(Token);

        // A Blueprint with no table or knowledge tells the model what the words mean, as LLM Chat's ontology did
        // (DEC-173); Chat, which was made to answer from sources, refused here.
        Assert.Empty(source.Queries);
        Assert.Contains("- Invoice: One bill", model.Messages[0].Text, StringComparison.Ordinal);
        Assert.Equal("OK", harness.Output(w => w.Answer)!.Text);
        Assert.Contains("- Invoice: One bill sent to one customer.", harness.Traces.Single(trace => trace.Kind == TraceKind.Info).Details!["pack"], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_LoweredLabel_TracesFCH7601First()
    {
        var lowered = Invoices with
        {
            Slots = Invoices.Slots.SetItem("email", Invoices.Slots["email"] with
            {
                Annotations = OntologyMap.Of(
                    (OntologyAnnotations.Sensitivity, OntologyValue.Of("internal")),
                    (OntologyAnnotations.SensitivityOverride, OntologyValue.Map(OntologyMap.Of(("from", OntologyValue.Of("confidential")), ("reason", OntologyValue.Of("Test data")))))),
            }),
        };
        var harness = Harness(new RecordingChatClient(), new FakeTables()).WithInput(w => w.Blueprint, lowered).WithInput(w => w.Brief, "customers");

        await harness.RunAsync(Token);

        Assert.Equal(TraceKind.Warning, harness.Traces[0].Kind);
        Assert.StartsWith(IssueCodes.SensitivityLowered, harness.Traces[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_BriefAndBlueprint_SendsThePackAsASystemMessage()
    {
        var model = new RecordingChatClient();
        var harness = new WidgetTestHarness<HubWidget>(
                null,
                services => services.AddSingleton<IChatClientProvider>(new FakeChatClientProvider(_ => model)))
            .Linked(TestAgents.On("Local", "llama3.2"))
            .WithInput(w => w.Brief, "Summarise the invoices")
            .WithInput(w => w.Blueprint, Invoices);

        await harness.RunAsync(Token);

        Assert.Equal(ChatRole.System, model.Messages[0].Role);
        Assert.Contains("- Invoice: One bill", model.Messages[0].Text, StringComparison.Ordinal);
        Assert.Equal("Summarise the invoices", model.Messages[^1].Text);
        Assert.Contains("- Invoice: One bill", Assert.Single(harness.Traces, trace => trace.Details?.ContainsKey("pack") == true).Details!["pack"], StringComparison.Ordinal);
    }

    private static WidgetTestHarness<HubWidget> Harness(RecordingChatClient model, FakeTables source, IOntologies? ontologies = null) =>
        new WidgetTestHarness<HubWidget>(
            null,
            services =>
            {
                services.AddSingleton<IChatClientProvider>(new FakeChatClientProvider(_ => model)).AddSingleton<IDataTableSource>(source);
                if (ontologies is not null)
                {
                    services.AddSingleton(ontologies);
                }
            }).Linked(TestAgents.On("Local", "llama3.2"));

    // Reads as the real source does under an ontology: the confirmed columns, Confidential ones labelled.
    private sealed class FakeTables : IDataTableSource
    {
        public List<DataTableQuery> Queries { get; } = [];

        // When set, every read says it was cut, with this many rows in the source.
        public long? TotalRows { get; init; }

        public Task<Table> ReadAsync(DataTableQuery query, CancellationToken cancellationToken)
        {
            Queries.Add(query);
            Table table = query.Sql is not null ? new("Query", [new("name", ColumnType.Text)], [["Ana"]])
                : query.Table == "customers"
                ? new("Customer", [new("id", ColumnType.Number), new("name", ColumnType.Text), new TableColumn("email", ColumnType.Text) { Sensitivity = Sensitivity.Confidential }], [[1m, "Ana", Email]])
                : new("Invoice", [new("id", ColumnType.Number), new("customer_id", ColumnType.Number), new("amount", ColumnType.Number)], [[10m, 1m, 250m]]);
            return Task.FromResult(TotalRows is null ? table : new Table(table.Name, table.Columns, table.Rows) { Truncated = true, TotalRows = TotalRows });
        }
    }

    private sealed class Ontologies(params OntologyDocument[] documents) : IOntologies
    {
        public Task<OntologyDocument?> FindAsync(string name, CancellationToken cancellationToken) =>
            Task.FromResult(documents.FirstOrDefault(document => document.Name == name));
    }
}
