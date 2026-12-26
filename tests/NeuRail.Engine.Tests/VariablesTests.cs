using System.Text.Json.Nodes;
using NeuRail.Core.Catalog;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Variables;
using NeuRail.Core.Widgets;
using NeuRail.Widgets.Inputs;
using NeuRail.Widgets.Logic;
using NeuRail.Widgets.Prompts;
using Microsoft.Extensions.DependencyInjection;
using static NeuRail.Engine.Tests.Workflows;

namespace NeuRail.Engine.Tests;

/// <summary>Variables in a run (R9.8 to R9.11, DEC-161): the closest value wins, and every variable is an output that can be linked.</summary>
public sealed class VariablesTests
{
    private static readonly WidgetCatalog Catalog = new([typeof(VariablesWidget), typeof(BriefWidget), typeof(SetVariableWidget), typeof(ScopesProbe)]);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // The run, then the workflow, then the project, then the workspace.
    [Theory]
    [InlineData(null, null, null, "workspace")]
    [InlineData(null, null, "project", "project")]
    [InlineData(null, "workflow", "project", "workflow")]
    [InlineData("run", "workflow", "project", "run")]
    public async Task Run_OneNameInSeveralPlaces_TheClosestWins(string? run, string? workflow, string? project, string expected)
    {
        WidgetNode[] variables = workflow is null ? [] : [Rows(new VariableRow("Region") { From = run is null ? VariableSource.Here : VariableSource.Run, Value = workflow })];
        var options = new RunOptions
        {
            Inputs = run is null ? new Dictionary<string, string>() : new Dictionary<string, string> { ["region"] = run },
            ProjectVariables = project is null ? new Dictionary<string, string>() : new Dictionary<string, string> { ["REGION"] = project },
        };

        var events = await Harness(("Region", "workspace")).RunAsync(Workflow([Brief("$var:Region"), .. variables]), options, Token);

        Assert.Equal(expected, events.OfType<WidgetSucceeded>().Single(step => step.WidgetId == "brief").Outputs[0].Text);
    }

    [Fact]
    public async Task Run_RowsFromTheProjectAndTheWorkspace_ReadThatPlace_AndADefaultCanNameOne()
    {
        var workflow = Workflow([
            Rows(new("Region") { From = VariableSource.Workspace }, new("Year") { From = VariableSource.Run, Type = VariableType.Number, Value = "$var:DefaultYear" }, new("Title") { Value = "$var:Region $var:Year" }),
            Brief("$var:Title")]);

        var events = await Harness(("Region", "EMEA"), ("DefaultYear", "2026")).RunAsync(workflow, new RunOptions { ProjectVariables = new Dictionary<string, string> { ["Region"] = "APAC" } }, Token);

        Assert.Equal("EMEA 2026", events.OfType<WidgetSucceeded>().Single(step => step.WidgetId == "brief").Outputs[0].Text);
    }

    [Fact]
    public async Task Run_LinkFromAVariable_CarriesItsValue()
    {
        var workflow = Workflow([Rows(new("Region") { Value = "EMEA" }, new("Hire_year") { Value = "2026" }), Brief("{input}")], ("start.hireYear", "brief.input"));

        var events = await Harness().RunAsync(workflow, Token);

        Assert.Equal(["values", "region", "hireYear"], events.OfType<WidgetSucceeded>().First().Outputs.Select(output => output.PortId));
        Assert.Equal("2026", events.OfType<WidgetSucceeded>().Last().Outputs[0].Text);
    }

    [Fact]
    public void Validate_LinkFromAVariableThatIsGone_IsAnUnknownPort_AndItsAdviceNamesTheOthers()
    {
        var workflow = Workflow([Rows(new VariableRow("Region") { Value = "EMEA" }), Brief("{input}")], ("start.note", "brief.input"));

        var issue = Assert.Single(new WorkflowValidator(Catalog).Validate(workflow), issue => issue.Code == IssueCodes.UnknownPort);

        Assert.Equal("Its outputs: values, region.", issue.Recommendation);
    }

    // Security review of M32 to M34: a file can hold any number of rows, and a link per widget that names a port of them.
    [Fact]
    public void Validate_FarMoreRowsThanAWidgetHolds_IsReportedWithoutGoingThroughThem()
    {
        var rows = new JsonArray([.. Enumerable.Range(0, 200_000).Select(i => (JsonNode)new JsonObject { ["name"] = $"V{i}" })]);
        var workflow = Workflow(
            [Node("start", VariablesWidget.TypeId, new JsonObject { ["rows"] = rows }), Brief("{input}")],
            [.. Enumerable.Range(0, 500).Select(i => ($"start.none{i}", "brief.input"))]);
        var clock = System.Diagnostics.Stopwatch.StartNew();

        var issues = new WorkflowValidator(Catalog).Validate(workflow);

        // Comparing every row with every other would take minutes.
        Assert.InRange(clock.Elapsed.TotalSeconds, 0, 20);
        Assert.Contains(issues, issue => issue.Code == IssueCodes.InvalidPropertyValue && issue.Message.Contains("at most 50 rows", StringComparison.Ordinal));
        var ports = issues.First(issue => issue.Code == IssueCodes.UnknownPort).Recommendation!;
        Assert.EndsWith("v18 and 31 more.", ports, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_ATextThatNamesALongVariableOften_StopsBeforeItIsBuilt()
    {
        var often = string.Concat(Enumerable.Repeat("$var:Policy ", 5_000));
        var policy = new VariableRow("Policy") { Type = VariableType.LongText, Value = new string('a', VariableTypes.MaxLongLength) };

        var property = await Harness().RunAsync(Workflow([Rows(policy), Brief(often)]), Token);
        var row = await Harness(("Policy", policy.Value!)).RunAsync(Workflow([Rows(new VariableRow("Twice") { Type = VariableType.LongText, Value = often })]), Token);

        Assert.Contains("take at most 1,000,000 characters", Assert.Single(property.OfType<WidgetFailed>()).Message, StringComparison.Ordinal);
        Assert.Contains("longer than 100,000 characters", Assert.Single(row.OfType<WidgetFailed>()).Message, StringComparison.Ordinal);
    }

    // The limit is one for all of a widget's settings: many pairs with a few variables each add up too.
    [Fact]
    public async Task Run_ManyValuesThatEachNameALongVariable_StopsAtOneLimitForAll()
    {
        var policy = new VariableRow("Policy") { Type = VariableType.LongText, Value = new string('a', VariableTypes.MaxLongLength) };
        var versions = new JsonObject(Enumerable.Range(1, 1_000).Select(i => KeyValuePair.Create($"{i}", (JsonNode?)JsonValue.Create("$var:Policy $var:Policy"))));
        var brief = Node("brief", BriefWidget.TypeId, new JsonObject { ["brief"] = "Hi", ["versions"] = versions });

        var events = await Harness().RunAsync(Workflow([Rows(policy), brief]), Token);

        Assert.Contains("take at most 1,000,000 characters", Assert.Single(events.OfType<WidgetFailed>()).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_AResultsNameCutInsideASecret_IsMaskedFirst()
    {
        const string key = "sk-abcdefghijklmnopqrstuvwx";
        var note = new VariableRow("Note") { Value = new string('a', ResultSettings.MaxNameLength - 10) + " " + key + new string(' ', 5) + "b" };

        var events = await Harness().RunAsync(Workflow([Rows(note), Brief("Hi") with { Result = new ResultSettings { Name = "$var:Note" } }]), Token);

        Assert.DoesNotContain("sk-", events.OfType<ResultPublished>().Single(result => result.WidgetId == "brief").Title, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_AResultsNameWithALongVariable_IsCut()
    {
        var policy = new VariableRow("Policy") { Type = VariableType.LongText, Value = new string('a', 5_000) };

        var events = await Harness().RunAsync(Workflow([Rows(policy), Brief("Hi") with { Result = new ResultSettings { Name = "$var:Policy and $var:Policy" } }]), Token);

        var title = events.OfType<ResultPublished>().Single(result => result.WidgetId == "brief").Title;
        Assert.NotNull(title);
        Assert.Equal(ResultSettings.MaxNameLength, title.Length);
        Assert.EndsWith("…", title, StringComparison.Ordinal);
    }

    // R9.11: more than a text variable holds, whole in the variable and on the output; a text one says what to do.
    [Fact]
    public async Task Run_LongText_IsReadWhole()
    {
        var text = new string('a', VariableTypes.MaxLongLength);

        var events = await Harness().RunAsync(Workflow([Rows(new VariableRow("Policy") { Type = VariableType.LongText, Value = text }), Brief("$var:Policy") with { Result = new ResultSettings { Show = true } }]), Token);

        Assert.Equal(text, events.OfType<ResultPublished>().Single(result => result.WidgetId == "brief").Value);
    }

    [Theory]
    [InlineData("$api:Key")]
    [InlineData("$var:Other")]
    public async Task Run_AnswerThatBringsInAReference_IsRefused(string answer)
    {
        var workflow = Workflow([Rows(new VariableRow("Note") { From = VariableSource.Run })]);

        var events = await Harness(("Other", "x")).RunAsync(workflow, new RunOptions { Inputs = new Dictionary<string, string> { ["Note"] = answer } }, Token);

        Assert.Contains("which a variable can't hold", Assert.Single(events.OfType<WidgetFailed>()).Message, StringComparison.Ordinal);
    }

    // What a widget gets to read variables through is an object of its own: the run's references also hold key values.
    [Fact]
    public async Task Services_VariableScopes_IsNotTheRunsReferences()
    {
        var events = await Harness().RunAsync(Workflow([Node("probe", "test.scopes")]), Token);

        Assert.Equal("VariableScopes: no", events.OfType<WidgetSucceeded>().Single().Outputs[0].Text);
    }

    private static WidgetNode Rows(params VariableRow[] rows) =>
        Node("start", VariablesWidget.TypeId, new JsonObject { ["rows"] = new JsonArray([.. rows.Select(row => (JsonNode)row.ToJson())]) });

    private static WidgetNode Brief(string text) => Node("brief", BriefWidget.TypeId, new JsonObject { ["brief"] = text });

    private static EngineHarness Harness(params (string Name, string Value)[] workspace) => new(
        services: new ServiceCollection().AddSingleton<IWorkspaceReferences>(new Workspace(workspace.ToDictionary(each => each.Name, each => each.Value, StringComparer.OrdinalIgnoreCase))).BuildServiceProvider(),
        catalog: Catalog);

    private sealed class Workspace(IReadOnlyDictionary<string, string> variables) : IWorkspaceReferences
    {
        public Task<IReadOnlyDictionary<string, string>> GetVariablesAsync(CancellationToken cancellationToken) => Task.FromResult(variables);

        public Task<ApiKeyGrant> UseApiKeyAsync(ApiKeyUse use, CancellationToken cancellationToken) => Task.FromResult(ApiKeyGrant.Missing(use.Name));

        public Task<string?> GetSettingsStampAsync(string editor, string name, CancellationToken cancellationToken) => Task.FromResult<string?>(null);
    }

    [Widget("test.scopes", "Scopes", "Test")]
    internal sealed class ScopesProbe : WidgetBase
    {
        [Output("Text")]
        public Output<string> Text { get; } = new();

        protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
        {
            var scopes = context.Services.GetService(typeof(IVariableScopes))!;
            context.Set(Text, $"{scopes.GetType().Name}: {(scopes is RunReferences ? "yes" : "no")}");
            return Task.CompletedTask;
        }
    }
}
