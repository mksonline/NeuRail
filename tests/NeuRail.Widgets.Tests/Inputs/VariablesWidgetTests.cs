using System.Text.Json.Nodes;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Variables;
using NeuRail.Core.Widgets;
using NeuRail.TestKit;
using NeuRail.Widgets.Inputs;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Tests.Inputs;

public sealed class VariablesWidgetTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Execute_RowsOfEachSource_SetsVariablesAndOutputs()
    {
        var harness = Harness(
            [
                new("Region") { From = VariableSource.Project }, new("Currency") { From = VariableSource.Workspace },
                new("Year") { From = VariableSource.Run, Type = VariableType.Number, Value = "$var:DefaultYear" }, new("Note") { Value = "$var:Region" },
                new("Client") { From = VariableSource.Run },
            ],
            new Scopes { Project = { ["Region"] = "EMEA" }, Workspace = { ["Currency"] = "EUR", ["DefaultYear"] = "2026" } });

        await harness.RunAsync(Token);

        // Nobody answered for Client and it isn't required, so it isn't set.
        Assert.Equal(new Dictionary<string, string> { ["Region"] = "EMEA", ["Currency"] = "EUR", ["Year"] = "2026", ["Note"] = "EMEA" }, harness.Context.Variables);
        Assert.Equal(harness.Context.Variables, harness.Context.VariableOutputs);
        Assert.Equal("Region: EMEA\nCurrency: EUR\nYear: 2026\nNote: EMEA", harness.Output(w => w.Values));
    }

    [Fact]
    public async Task Execute_AnswerGivenForTheRun_WinsOverTheDefault()
    {
        var harness = Harness([new("Year") { From = VariableSource.Run, Type = VariableType.Number, Value = "2026" }], new Scopes(), ("YEAR", "2025"));

        await harness.RunAsync(Token);

        Assert.Equal("2025", harness.Context.Variables["Year"]);
    }

    public static TheoryData<VariableRow, string> Failing => new()
    {
        { new("Year") { From = VariableSource.Run, Required = true }, "Year has no value." },
        { new("Region") { From = VariableSource.Project }, "The project has no variable named Region." },
        { new("Region") { From = VariableSource.Workspace }, "The workspace has no variable named Region." },
        { new("Year") { From = VariableSource.Run, Type = VariableType.Number, Value = "$var:Word" }, "The value of Year must be a number, written with a dot, such as 0.10." },
    };

    [Theory]
    [MemberData(nameof(Failing))]
    public async Task Execute_NoOrWrongValue_FailsNamingTheRow(VariableRow row, string message)
    {
        var exception = await Assert.ThrowsAsync<WidgetException>(() => Harness([row], new Scopes { Workspace = { ["Word"] = "soon" } }).RunAsync(Token));

        Assert.Equal(message, exception.Message);
    }

    [Fact]
    public async Task Execute_Cancelled_Throws() =>
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Harness([new("Note") { Value = "Hi" }], new Scopes()).RunAsync(new CancellationToken(canceled: true)));

    [Fact]
    public void Widget_WithRows_RoundTripsThroughJson() => WidgetAssert.RoundTrips<VariablesWidget>(w => w.Rows =
    [
        new("Region") { From = VariableSource.Project }, new("Year") { From = VariableSource.Run, Type = VariableType.Number, Required = true, Value = "2026" },
        new("Brief") { Type = VariableType.LongText, Value = "One\nTwo" },
    ]);

    [Fact]
    public void Validate_WrongRow_NameTwice_AndNamesTooClose_AreReportedAtTheirRow()
    {
        var widget = new VariablesWidget
        {
            Rows = [new("My note") { Value = "x" }, new("Year") { Value = "1" }, new("year") { Value = "2" }, new("Hire_year") { Value = "3" }, new("hireYear") { Value = "4" }],
        };

        Assert.Equal(
            [("rows.0", IssueSeverity.Error), ("rows.2", IssueSeverity.Error), ("rows.4", IssueSeverity.Warning)],
            widget.Validate().Select(issue => (issue.Path!, issue.Severity)));
    }

    // R9.10: the ports a node has are its type's and one per variable, by one rule for the editor, Check and the engine.
    [Theory]
    [InlineData("Region", "region")]
    [InlineData("Hire_year", "hireYear")]
    [InlineData("_2024", "v2024")]
    [InlineData("URL", "url")]
    [InlineData("Values", "valuesVariable")]
    [InlineData("not a name", null)]
    public void OutputIdOf_AName_IsItsCamelCase(string name, string? id) =>
        Assert.Equal(id, WidgetDescriptor.Create<VariablesWidget>().OutputIdOf(name));

    [Fact]
    public void Descriptor_Always_HasNoInputs_AndOneOutputPerRow()
    {
        var descriptor = WidgetDescriptor.Create<VariablesWidget>();
        var rows = new JsonObject { ["rows"] = new JsonArray(new VariableRow("Region") { From = VariableSource.Project }.ToJson(), new VariableRow("Note") { Value = "x" }.ToJson(), new VariableRow("note") { Value = "y" }.ToJson()) };

        Assert.Equal(("flowchemy.start", "Variables", 2, true), (descriptor.TypeId, descriptor.Name, descriptor.Version, descriptor.IsStarter));
        Assert.Empty(descriptor.Inputs);
        Assert.Equal(["values"], descriptor.OutputsOf(null).Select(port => port.Id));
        Assert.Equal([("values", "All values"), ("region", "Region"), ("note", "Note")], descriptor.OutputsOf(rows).Select(port => (port.Id, port.Label)));
        Assert.Equal(Editors.Variables, Assert.Single(descriptor.Properties).Editor);
    }

    private static WidgetTestHarness<VariablesWidget> Harness(VariableRow[] rows, Scopes scopes, params (string Name, string Value)[] answers) =>
        new(w => w.Rows = rows, services => services.AddSingleton<IVariableScopes>(scopes)
            .AddSingleton<IRunInputs>(new Answers(answers.ToDictionary(each => each.Name, each => each.Value, StringComparer.OrdinalIgnoreCase))));

    private sealed record Answers(IReadOnlyDictionary<string, string> Values) : IRunInputs;

    // What a run gives the widget: whole-text references only, which is all these tests write.
    private sealed class Scopes : IVariableScopes
    {
        public Dictionary<string, string> Project { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, string> Workspace { get; } = new(StringComparer.OrdinalIgnoreCase);

        public ValueTask<string?> FindAsync(VariableSource source, string name, CancellationToken cancellationToken) =>
            ValueTask.FromResult((source == VariableSource.Project ? Project : Workspace).GetValueOrDefault(name));

        public ValueTask<string> FillAsync(string text, CancellationToken cancellationToken) =>
            ValueTask.FromResult(text.StartsWith("$var:", StringComparison.Ordinal) ? Project.GetValueOrDefault(text[5..]) ?? Workspace[text[5..]] : text);
    }
}
