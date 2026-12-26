using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.TestKit;
using NeuRail.Widgets.Data;
using NeuRail.Widgets.Loaders;
using NeuRail.Widgets.Tests.Models;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Tests.Data;

/// <summary>Data Map (C6): outputs the named workspace ontology, and its checks.</summary>
public sealed class DataMapWidgetTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Execute_KnownOntology_OutputsItUnderItsSavedName()
    {
        // The document calls itself "sales_model"; Chat checks reads against the name it is saved under (M12e).
        var document = new OntologyDocument { Name = "sales_model", Id = "https://neurail.local/onto/sales" };
        var harness = new WidgetTestHarness<DataMapWidget>(w => w.OntologyName = " $onto:Sales ", services => services.AddSingleton<IOntologies>(new Ontologies(("Sales", document))));
        harness.Context.LinkedOutputs = new HashSet<string> { "ontology" };

        await harness.RunAsync(Token);

        var output = harness.Output(w => w.Ontology)!;
        Assert.Equal(("Sales", document.Id), (output.Name, output.Id));
        Assert.Same(document.Classes, output.Classes);
    }

    [Fact]
    public async Task Execute_UnknownOntology_SaysWhichNameIsMissing()
    {
        var harness = new WidgetTestHarness<DataMapWidget>(w => w.OntologyName = "$onto:Gone", services => services.AddSingleton<IOntologies>(new Ontologies()));

        var error = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains("\"Gone\"", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_NoOntology_IsARequiredProperty()
    {
        var harness = new WidgetTestHarness<DataMapWidget>(configureServices: services => services.AddSingleton<IOntologies>(new Ontologies()));

        await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));
    }

    [Fact]
    public async Task Execute_JoinedNotLinked_ReadsNothing()
    {
        var source = new FakeSource();
        var harness = Joining(source);
        harness.Context.LinkedOutputs = new HashSet<string> { "ontology" };

        await harness.RunAsync(Token);

        Assert.Empty(source.Queries);
        Assert.Empty(harness.Traces);
        Assert.Null(harness.Output(w => w.Joined));
    }

    [Fact]
    public async Task Execute_AcrossTwoSources_GivesOneRowEach()
    {
        var source = new FakeSource();
        var harness = Joining(source);

        await harness.RunAsync(Token);

        var joined = harness.Output(w => w.Joined)!;
        Assert.Equal([101m, 102m, 103m], joined.Rows.Select(row => row[0]));
        Assert.Equal(["$store:HR/photos/101.jpg", "$store:HR/photos/102.jpg", null], joined.Rows.Select(row => row[joined.IndexOf("photo")]));
        Assert.Equal("Oslo", joined.Rows[0][joined.IndexOf("department_location_city")]);
        // Each thing once, under the map's own ontology and only its confirmed columns.
        Assert.Equal(["Employee", "Department", "Photo", "Location"], source.Queries.Select(query => query.Thing));
        Assert.All(source.Queries, query => Assert.Equal("Hr", query.Ontology));
        Assert.Equal(4, harness.Traces.Count(trace => trace.Kind == TraceKind.Query));
        Assert.Contains(harness.Traces, trace => trace.Message.Contains("photo → Photo: 2 of 3", StringComparison.Ordinal));
        Assert.DoesNotContain(harness.Traces, trace => trace.Message.Contains("Elena", StringComparison.Ordinal) || trace.Details?.Values.Any(value => value.Contains("Elena", StringComparison.Ordinal)) == true);
        Assert.Empty(harness.Context.Reported);
    }

    [Fact]
    public async Task Execute_NoModel_IsAsked()
    {
        // The provider that is here fails the step when it is asked for a model.
        var harness = Joining(new FakeSource(), services => services.AddSingleton<IChatClientProvider>(new FakeChatClientProvider(_ => throw new InvalidOperationException("A model was asked."))));

        await harness.RunAsync(Token);

        Assert.NotNull(harness.Output(w => w.Joined));
    }

    [Fact]
    public async Task Execute_LinkedTablesFloor_Counts()
    {
        var source = new FakeSource();
        var harness = Joining(source)
            .WithInput(w => w.Tables, new TableSource("hr", "employees"))
            .WithInput(w => w.Tables, new TableSource("HR", "departments") { Floor = Sensitivity.Confidential })
            .WithInput(w => w.Documents, new Knowledge("HR", string.Empty, []));

        await harness.RunAsync(Token);

        Assert.Equal([Sensitivity.Confidential, Sensitivity.Confidential, null, null], source.Queries.Select(query => query.Floor));
    }

    [Fact]
    public async Task Execute_LinkedTablesOwnOntology_MasksToo()
    {
        var other = JoinPlanTests.Read("""
            name: Pay
            classes:
              Worker: { slots: [who, name], annotations: { neurail.source: HR, neurail.table: dbo.Employees } }
            slots:
              who: { annotations: { neurail.column: empid, neurail.sensitivity: confidential } }
              name: { annotations: { neurail.sensitivity: public } }
            """);
        var harness = Joining(new FakeSource(), more: ("Pay", other))
            .WithInput(w => w.Tables, new TableSource("hr", "employees", "Pay"))
            .WithInput(w => w.Documents, new Knowledge("HR", string.Empty, []));

        await harness.RunAsync(Token);

        // The key, and what is found by it: a manager's ID is one too, with what the manager's row holds (DEC-175: a
        // link with a Confidential side hides everything found along it), and a photo is named after it.
        var joined = harness.Output(w => w.Joined)!;
        Assert.Equal(["EmpID", "manager_EmpID", "manager_name", "photo"], joined.Columns.Where(column => column.Sensitivity == Sensitivity.Confidential).Select(column => column.Name));
        Assert.Null(joined.Columns[joined.IndexOf("name")].Sensitivity);
    }

    [Fact]
    public async Task Execute_LinkedTablesOwnOntologyIsGone_Stops()
    {
        var harness = Joining(new FakeSource()).WithInput(w => w.Tables, new TableSource("hr", "employees", "Gone"));

        var error = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains("\"Gone\"", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_UnknownRowsOf_NamesTheThings()
    {
        var harness = Joining(new FakeSource());
        harness.Widget.RowsOf = "Invoice";

        var error = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains("Employee", error.Recommendation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_ASourceThatIsNotLinked_IsSaid()
    {
        var harness = Joining(new FakeSource()).WithInput(w => w.Tables, new TableSource("hr", "employees"));

        await harness.RunAsync(Token);

        var said = Assert.Single(harness.Context.Reported);
        Assert.Equal((IssueCodes.JoinedDataIncomplete, IssueSeverity.Info), (said.Code, said.Severity));
        Assert.Contains("Photo", said.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_MoreRowsThanAreRead_Warns()
    {
        var harness = Joining(new FakeSource { Truncated = true });

        await harness.RunAsync(Token);

        Assert.Equal((IssueCodes.JoinedDataIncomplete, IssueSeverity.Warning), (Assert.Single(harness.Context.Reported).Code, harness.Context.Reported[0].Severity));
        Assert.Contains("Only the first 3 rows of Employee were read", harness.Context.Reported[0].Message, StringComparison.Ordinal);
    }

    // R9.3: a cut is said with both numbers, in the step's issue and on the table itself.
    [Fact]
    public async Task Execute_MoreRowsThanAreRead_SaysBothNumbers()
    {
        var harness = Joining(new FakeSource { Truncated = true, TotalRows = 5_000 });

        await harness.RunAsync(Token);

        Assert.Contains("Only 3 of 5,000 rows of Employee were read, so the rest are missing.", Assert.Single(harness.Context.Reported).Message, StringComparison.Ordinal);
        Assert.Equal("3 of 5,000 rows", harness.Output(w => w.Joined)!.Cut);
    }

    // R9.1: a Data Table opens its own table and no other of its connection.
    [Fact]
    public async Task Execute_OneTableOfAConnectionLinked_ReadsOnlyThatTable()
    {
        var source = new FakeSource();
        var harness = Joining(source).WithInput(w => w.Tables, new TableSource("hr", "employees"));

        await harness.RunAsync(Token);

        Assert.Equal(["Employee"], source.Queries.Select(query => query.Thing));
        Assert.Contains("Department: its table departments in hr isn't linked", Assert.Single(harness.Context.Reported).Message, StringComparison.Ordinal);
    }

    // A Data Source still opens the tables of its store, or of the folder and file types it is narrowed to.
    [Theory]
    [InlineData("", null, new[] { "Photo", "Location" })]
    [InlineData("photos", null, new[] { "Photo" })]
    [InlineData("", ".csv", new[] { "Location" })]
    [InlineData("elsewhere", null, new string[0])]
    public async Task Execute_ADataSourceLinked_OpensItsStoreOrFolder(string folder, string? type, string[] read)
    {
        var source = new FakeSource();
        var harness = Joining(source)
            .WithInput(w => w.Tables, new TableSource("hr", "employees"))
            .WithInput(w => w.Tables, new TableSource("hr", "departments"))
            .WithInput(w => w.Documents, new Knowledge("hr", folder, type is null ? [] : [type]));

        await harness.RunAsync(Token);

        Assert.Equal(["Employee", "Department", .. read], source.Queries.Select(query => query.Thing));
    }

    [Fact]
    public void RowsOf_RoundTrips() =>
        WidgetAssert.RoundTrips<DataMapWidget>(w => { w.OntologyName = "$onto:Hr"; w.RowsOf = "Employee"; });

    [Theory]
    [InlineData(null, 0)]
    [InlineData("$onto:Sales", 0)]
    [InlineData("Sales", 1)]
    [InlineData("$onto:A and $onto:B", 1)]
    public void Validate_OntologyName_MustBeOneReference(string? name, int problems) =>
        Assert.Equal(problems, new DataMapWidget { OntologyName = name }.Validate().Count(issue => issue.Path == "ontologyName"));

    [Theory]
    [InlineData("$onto:Sales", 0)]
    [InlineData("Sales", 1)]
    public void Validate_DataSourceOntology_MustBeOneReference(string name, int problems) =>
        Assert.Equal(problems, new DataSourceWidget { Store = "$store:Docs", Ontology = name }.Validate().Count(issue => issue.Path == "ontology" && issue.Code == IssueCodes.InvalidPropertyValue));

    [Fact]
    public void Widget_RoundTripsThroughJson() =>
        WidgetAssert.RoundTrips<DataMapWidget>(w => w.OntologyName = "$onto:Sales");

    private static WidgetTestHarness<DataMapWidget> Joining(FakeSource source, Action<IServiceCollection>? configure = null, params (string Saved, OntologyDocument Document)[] more) =>
        new(
            w => w.OntologyName = "$onto:Hr",
            services =>
            {
                services.AddSingleton<IOntologies>(new Ontologies([("Hr", JoinPlanTests.Read(JoinPlanTests.Hr)), .. more])).AddSingleton<IDataTableSource>(source);
                configure?.Invoke(services);
            });

    private sealed class FakeSource : IDataTableSource
    {
        public List<DataTableQuery> Queries { get; } = [];

        public bool Truncated { get; init; }

        public long? TotalRows { get; init; }

        public Task<Table> ReadAsync(DataTableQuery query, CancellationToken cancellationToken)
        {
            Queries.Add(query);
            var read = JoinedRowsTests.Tables()[query.Thing!];
            return Task.FromResult(new Table(read.Name, read.Columns, read.Rows) { Truncated = Truncated, TotalRows = TotalRows });
        }
    }

    private sealed class Ontologies(params (string Saved, OntologyDocument Document)[] documents) : IOntologies
    {
        public Task<OntologyDocument?> FindAsync(string name, CancellationToken cancellationToken) =>
            Task.FromResult<OntologyDocument?>(documents.FirstOrDefault(d => d.Saved == name).Document);
    }
}
