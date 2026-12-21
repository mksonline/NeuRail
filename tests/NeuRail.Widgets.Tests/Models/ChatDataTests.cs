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

/// <summary>Chat over tables (spec §5.6): the context pack, reads per source on confirmed things only, masked values and the trace.</summary>
public sealed class ChatDataTests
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
            .WithInput(w => w.Ontology, Invoices)
            .WithInput(w => w.Question, "Total invoiced per customer?");

        await harness.RunAsync(Token);

        Assert.Equal(["customers", "invoices"], source.Queries.Select(query => query.Table));
        Assert.All(source.Queries, query => Assert.Equal("Sales", query.Ontology));
        Assert.All(source.Queries, query => Assert.Equal(ChatWidget.MaxDataRows, query.MaxRows));
        var system = model.Messages.First().Text;
        Assert.Contains("Each Invoice customer → one Customer", system, StringComparison.Ordinal);
        Assert.Contains("Values shown as •••• are confidential", system, StringComparison.Ordinal);
        var prompt = model.Messages.Last().Text;
        Assert.Contains("<data thing=\"Customer\">", prompt, StringComparison.Ordinal);
        Assert.Contains("<data thing=\"Invoice\">", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain(Email, prompt, StringComparison.Ordinal);
        Assert.Contains(SensitivityHints.Mask, prompt, StringComparison.Ordinal);
        Assert.Equal(["before", ChatWidget.BeforeQuery, ChatWidget.BeforeQuery], harness.Context.Checkpoints);
        Assert.Equal(
            [TraceKind.Info, TraceKind.Decision, TraceKind.Query, TraceKind.Output, TraceKind.Query, TraceKind.Output, TraceKind.Decision],
            harness.Traces.Select(trace => trace.Kind));
        Assert.Contains("- Customer: One customer we bill.", harness.Traces[0].Details!["pack"], StringComparison.Ordinal);
        Assert.Equal("SELECT id, name, email FROM customers (at most 200 rows, confirmed details only)", harness.Traces[2].Details!["query"]);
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
            .WithInput(w => w.Question, "list customers");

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
            .WithInput(w => w.Ontology, Invoices)
            .WithInput(w => w.Question, "customers");

        await harness.RunAsync(Token);

        Assert.Empty(source.Queries);
        Assert.Contains(harness.Traces, trace => trace.Message == "Not read: Customer: its source invoices isn't linked.");
    }

    [Fact]
    public async Task Execute_TablesWithoutAnOntology_FailsWithAHint()
    {
        var harness = Harness(new RecordingChatClient(), new FakeTables())
            .WithInput(w => w.Tables, new TableSource("invoices", "customers"))
            .WithInput(w => w.Question, "customers");

        var failure = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains("none of them names an ontology", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_UnknownOntology_Fails()
    {
        var harness = Harness(new RecordingChatClient(), new FakeTables(), ontologies: new Ontologies())
            .WithInput(w => w.Tables, Customers)
            .WithInput(w => w.Question, "customers");

        var failure = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains("no ontology named \"Sales\"", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_NothingToAnswerFrom_Fails()
    {
        var harness = Harness(new RecordingChatClient(), new FakeTables()).WithInput(w => w.Question, "anything");

        var failure = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Equal("Chat has nothing to answer from.", failure.Message);
    }

    [Fact]
    public async Task Execute_OntologyWithoutTables_PackOnly()
    {
        var model = new RecordingChatClient();
        var source = new FakeTables();
        var harness = Harness(model, source).WithInput(w => w.Ontology, Invoices).WithInput(w => w.Question, "What is an invoice?");

        await harness.RunAsync(Token);

        // With nothing read and no passage, Chat says so rather than answer from the pack alone.
        Assert.Empty(source.Queries);
        Assert.Empty(model.Messages);
        Assert.Equal(ChatWidget.NoSourceAnswer, harness.Output(w => w.Answer)!.Text);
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
        var harness = Harness(new RecordingChatClient(), new FakeTables()).WithInput(w => w.Ontology, lowered).WithInput(w => w.Question, "customers");

        await harness.RunAsync(Token);

        Assert.Equal(TraceKind.Warning, harness.Traces[0].Kind);
        Assert.StartsWith(IssueCodes.SensitivityLowered, harness.Traces[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LlmChat_Ontology_SendsThePackAsASystemMessage()
    {
        var model = new RecordingChatClient();
        var harness = new WidgetTestHarness<LlmChatWidget>(
                w => { w.Credential = new CredentialRef("Local"); w.Model = "llama3.2"; },
                services => services.AddSingleton<IChatClientProvider>(new FakeChatClientProvider(_ => model)))
            .WithInput(w => w.Prompt, "Summarise the invoices")
            .WithInput(w => w.Ontology, Invoices);

        await harness.RunAsync(Token);

        Assert.Equal(ChatRole.System, model.Messages[0].Role);
        Assert.Contains("- Invoice: One bill", model.Messages[0].Text, StringComparison.Ordinal);
        Assert.Equal("Summarise the invoices", model.Messages[^1].Text);
        Assert.Equal(TraceKind.Info, Assert.Single(harness.Traces).Kind);
    }

    private static WidgetTestHarness<ChatWidget> Harness(RecordingChatClient model, FakeTables source, IOntologies? ontologies = null) =>
        new(
            w =>
            {
                w.Credential = new CredentialRef("Local");
                w.Model = "llama3.2";
            },
            services =>
            {
                services.AddSingleton<IChatClientProvider>(new FakeChatClientProvider(_ => model)).AddSingleton<IDataTableSource>(source);
                if (ontologies is not null)
                {
                    services.AddSingleton(ontologies);
                }
            });

    // Reads as the real source does under an ontology: the confirmed columns, Confidential ones labelled.
    private sealed class FakeTables : IDataTableSource
    {
        public List<DataTableQuery> Queries { get; } = [];

        public Task<Table> ReadAsync(DataTableQuery query, CancellationToken cancellationToken)
        {
            Queries.Add(query);
            Table table = query.Table == "customers"
                ? new("Customer", [new("id", ColumnType.Number), new("name", ColumnType.Text), new TableColumn("email", ColumnType.Text) { Sensitivity = Sensitivity.Confidential }], [[1m, "Ana", Email]])
                : new("Invoice", [new("id", ColumnType.Number), new("customer_id", ColumnType.Number), new("amount", ColumnType.Number)], [[10m, 1m, 250m]]);
            return Task.FromResult(table);
        }
    }

    private sealed class Ontologies(params OntologyDocument[] documents) : IOntologies
    {
        public Task<OntologyDocument?> FindAsync(string name, CancellationToken cancellationToken) =>
            Task.FromResult(documents.FirstOrDefault(document => document.Name == name));
    }
}
