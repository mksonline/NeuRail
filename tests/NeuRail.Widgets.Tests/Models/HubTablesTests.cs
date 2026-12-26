using NeuRail.Core.Data;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Ontology;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.TestKit;
using NeuRail.Widgets.Models;
using NeuRail.Widgets.Shared.ModelCalls;
using NeuRail.Widgets.Tests.Data;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Tests.Models;

/// <summary>
/// Exact numbers from a Hub (R10.16 to R10.19, DEC-175): its Table output joins the linked tables with no model and no
/// agent, and its agent asks NeuRail for totals over every row in place of adding up the rows it is shown.
/// </summary>
public sealed class HubTablesTests
{
    private static readonly TableSource Employees = new("hr", "employees", "Hr");

    private static readonly TableSource Departments = new("hr", "departments", "Hr");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static Dictionary<string, object?> Call(string formulas, string? groupBy = null, string? where = null, string? rowsOf = null)
    {
        var inputs = new Dictionary<string, object?> { ["formulas"] = formulas };
        foreach (var (name, value) in new[] { ("group_by", groupBy), ("where", where), ("one_row_per", rowsOf) }.Where(input => input.Item2 is not null))
        {
            inputs[name] = value;
        }

        return inputs;
    }

    [Fact]
    public async Task Execute_TableLinkedAndNoAgent_JoinsWithNoModel()
    {
        // The provider that is here fails the step when it is asked for a model.
        var source = new HrSource();
        var harness = Joining(source, services => services.AddSingleton<IChatClientProvider>(new FakeChatClientProvider(_ => throw new InvalidOperationException("A model was asked."))))
            .WithInput(w => w.Brief, "How many people per department?");
        harness.Context.LinkedOutputs = new HashSet<string> { "table" };

        await harness.RunAsync(Token);

        var table = harness.Output(w => w.Table)!;
        Assert.Equal(["EmpID", "name", "department_id", "department_name", "manager_EmpID", "manager_name"], table.Columns.Select(column => column.Name));
        Assert.Equal([[101m, "Elena", 1m, "Sales", null, null], [102m, "Priya", 1m, "Sales", 101m, "Elena"], [103m, "Tom", null, null, 101m, "Elena"]], table.Rows.Select(row => row.ToArray()));
        Assert.Null(harness.Output(w => w.Answer));

        // Each thing once, every row a table holds, under the tables' ontology, and shared with the run's other steps.
        Assert.Equal(["Employee", "Department"], source.Queries.Select(query => query.Thing));
        Assert.All(source.Queries, query => Assert.Equal(("Hr", TableLimits.MaxRows, true), (query.Ontology, query.MaxRows, query.ShareInRun)));
        Assert.Equal(2, harness.Traces.Count(trace => trace.Kind == TraceKind.Query));
        Assert.DoesNotContain(harness.Traces, trace => trace.Message.Contains("Elena", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Execute_TableNotLinked_ReadsNothing()
    {
        var source = new HrSource();
        var harness = Joining(source);
        harness.Context.LinkedOutputs = new HashSet<string> { "hub" };

        await harness.RunAsync(Token);

        Assert.Empty(source.Queries);
        Assert.Null(harness.Output(w => w.Table));
    }

    [Fact]
    public async Task Execute_OneRowPerNamed_StartsThere()
    {
        var harness = Joining(new HrSource());
        harness.Widget.RowsOf = "Department";
        harness.Context.LinkedOutputs = new HashSet<string> { "table" };

        await harness.RunAsync(Token);

        Assert.Equal([[1m, "Sales"], [2m, "Pay"]], harness.Output(w => w.Table)!.Rows.Select(row => row.ToArray()));
    }

    [Fact]
    public async Task Execute_SeveralRowsOnOneSide_GivesOneRowEach()
    {
        var source = new HrSource();
        source.Tables["Department"] = new("Department", source.Tables["Department"].Columns, [[1m, "Sales", "OSL"], [1m, "Sales North", "ROM"]]);
        var harness = Joining(source);
        harness.Context.LinkedOutputs = new HashSet<string> { "table" };

        await harness.RunAsync(Token);

        var table = harness.Output(w => w.Table)!;
        Assert.Equal(["Sales", "Sales North", "Sales", "Sales North", null], table.Rows.Select(row => row[table.IndexOf("department_name")]));
    }

    [Fact]
    public async Task Execute_TableLinkedAndNoTables_SaysWhatToLink()
    {
        var harness = new WidgetTestHarness<HubWidget>();
        harness.Context.LinkedOutputs = new HashSet<string> { "table" };

        var exception = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Equal(("The Hub has no tables to join.", "Link Data Tables' Source output to the Hub's Tables input."), (exception.Message, exception.Recommendation));
    }

    [Fact]
    public async Task Execute_TableLinkedAndNothingSaysHowTheTablesLink_SaysSo()
    {
        var harness = new WidgetTestHarness<HubWidget>(null, services => services.AddSingleton<IDataTableSource>(new HrSource()))
            .WithInput(w => w.Tables, new TableSource("hr") { Query = new QueryText("SELECT 1") });
        harness.Context.LinkedOutputs = new HashSet<string> { "table" };

        var exception = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Equal("The Hub can't join the linked tables: nothing says what they mean or how they link.", exception.Message);
    }

    [Fact]
    public void Descriptor_HasATableOutputAndOneRowPer()
    {
        var descriptor = WidgetDescriptor.Create<HubWidget>();

        Assert.Equal(["hub", "answer", "table"], descriptor.Outputs.Select(port => port.Id));
        Assert.Equal(BuiltInDataTypes.Table.Id, descriptor.Outputs[2].DataType);
        Assert.Contains(descriptor.Properties, property => property.Id == "rowsOf");
        Assert.Equal(1, descriptor.Version);
    }

    [Fact]
    public void Widget_WithOneRowPer_RoundTripsThroughJson() => WidgetAssert.RoundTrips<HubWidget>(w => w.RowsOf = "Bonus");

    [Fact]
    public async Task Execute_AgentAsksForTotals_GetsThemOverEveryRow()
    {
        var source = new HrSource { ShownRows = 5_000 };
        var model = new ScriptedChatClient().Calls((HubTotals.ToolName, Call("people = count(EmpID)", "department_name"))).Says("Sales has 2 people.");
        var harness = Asking(model, source);

        await harness.RunAsync(Token);

        // The model was offered the tool and told to use it; its result is the table NeuRail worked out.
        var (messages, options) = model.Requests[0];
        Assert.Equal(HubTotals.ToolName, Assert.Single(options!.Tools!).Name);
        Assert.Contains(HubAnswers.TotalsRule, messages[0].Text, StringComparison.Ordinal);

        // The question ends with the reminder, the last thing a small model reads; and the terminal says what is on offer.
        Assert.EndsWith(HubAnswers.TotalsReminder, model.Requests[0].Messages.Last(message => message.Role == Microsoft.Extensions.AI.ChatRole.User).Text, StringComparison.Ordinal);
        Assert.Contains(harness.Traces, trace => trace.Message == "The agent can ask NeuRail for totals over every row: one row per Employee.");
        Assert.Contains("one row per Employee and the columns: EmpID, name, department_id, department_name, manager_EmpID, manager_name.", Assert.Single(options.Tools!).Description, StringComparison.Ordinal);
        var call = harness.Context.ToolCalls.Single(each => each.State == ToolCallState.Succeeded);
        Assert.Contains("| Sales | 2 |", call.Result, StringComparison.Ordinal);

        // The rows shown were read first, at most 200 of each; the join reads each thing once more, whole, when the tool is called.
        Assert.Equal([HubAnswers.MaxDataRows, HubAnswers.MaxDataRows, TableLimits.MaxRows, TableLimits.MaxRows], source.Queries.Select(query => query.MaxRows));
        // The answer still says that the agent saw only some rows, and that the totals are of all of them.
        var answer = harness.Output(w => w.Answer)!.Text;
        Assert.StartsWith("Sales has 2 people.\n\nNot everything was read:\n", answer, StringComparison.Ordinal);
        Assert.Contains("- Employee: only 3 of 5,000 rows were shown to the agent; the totals are of every row.", answer, StringComparison.Ordinal);
        Assert.Contains("- Department: only 2 of 5,000 rows were shown to the agent; the totals are of every row.", answer, StringComparison.Ordinal);
        Assert.DoesNotContain("were read.", answer, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_CutTableAndTotalsOnOffer_ShowsTheAgentASampleAndSaysHowMany()
    {
        // 200 rows the agent can't add up anyway cost a small model its whole context, and with it the tool (DEC-175).
        var source = Many(30);
        var model = new ScriptedChatClient().Calls((HubTotals.ToolName, Call("people = count(EmpID)"))).Says("Thirty.");
        var harness = Asking(model, source);

        await harness.RunAsync(Token);

        var asked = model.Requests[0].Messages.Last(message => message.Role == Microsoft.Extensions.AI.ChatRole.User).Text;
        Assert.Contains("20 of 5,000 rows", asked, StringComparison.Ordinal);
        Assert.Contains("Person 20 ", asked, StringComparison.Ordinal);
        Assert.DoesNotContain("Person 21 ", asked, StringComparison.Ordinal);

        // Department has two rows and wasn't cut: it is shown whole.
        Assert.Contains("| 2 | Pay |", asked, StringComparison.Ordinal);
        Assert.Contains(harness.Traces, trace => trace.Message == "The agent can ask NeuRail for totals over every row: one row per Employee. It is shown 20 rows of Employee.");
        var answer = harness.Output(w => w.Answer)!.Text;
        Assert.Contains("- Employee: only 20 of 5,000 rows were shown to the agent; the totals are of every row.", answer, StringComparison.Ordinal);
        Assert.Contains(source.Queries, query => query.MaxRows == TableLimits.MaxRows);
    }

    [Fact]
    public async Task Execute_CutTableAndTotalsNotAskedFor_TheNoteSaysTheSample()
    {
        var model = new ScriptedChatClient().Says("Many.");
        var harness = Asking(model, Many(30));

        await harness.RunAsync(Token);

        Assert.Contains("- Employee: only 20 of 5,000 rows were read.", harness.Output(w => w.Answer)!.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_CutTableAndModelCantCallTools_ShowsEveryRowThatWasRead()
    {
        var model = new ScriptedChatClient().Reply(_ => throw NoTools()).Says("Many.");
        var harness = Asking(model, Many(30));

        await harness.RunAsync(Token);

        // Without the tool the rows are all the model has: it gets the 30 that were read, and the note says 30.
        var asked = model.Requests[1].Messages[^1].Text;
        Assert.Contains("Person 30 ", asked, StringComparison.Ordinal);
        Assert.DoesNotContain(HubAnswers.TotalsReminder, asked, StringComparison.Ordinal);
        Assert.Contains("- Employee: only 30 of 5,000 rows were read.", harness.Output(w => w.Answer)!.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_TotalsNotAskedFor_ReadsNoMoreAndTheNoteStays()
    {
        var source = new HrSource { ShownRows = 5_000 };
        var model = new ScriptedChatClient().Says("About two.");
        var harness = Asking(model, source);

        await harness.RunAsync(Token);

        Assert.Equal(2, source.Queries.Count);
        Assert.Contains("Employee: only 3 of 5,000 rows were read.", harness.Output(w => w.Answer)!.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_TheJoinIsCutToo_SaysBothNumbers()
    {
        var source = new HrSource { ShownRows = 5_000, AllRows = 20_000 };
        var model = new ScriptedChatClient().Calls((HubTotals.ToolName, Call("people = count(EmpID)"))).Says("Three.");
        var harness = Asking(model, source);

        await harness.RunAsync(Token);

        var text = harness.Output(w => w.Answer)!.Text;
        Assert.Contains("Employee: only 3 of 5,000 rows were shown to the agent.", text, StringComparison.Ordinal);
        Assert.Contains("The totals are of 3 of 20,000 rows only.", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_ModelCantCallTools_AnswersFromTheRowsShown()
    {
        var source = new HrSource { ShownRows = 5_000 };
        var model = new ScriptedChatClient()
            .Reply(_ => throw NoTools())
            .Says("About two.");
        var harness = Asking(model, source);

        await harness.RunAsync(Token);

        Assert.Equal(2, model.Requests.Count);
        Assert.Null(model.Requests[1].Options?.Tools);
        Assert.DoesNotContain(HubAnswers.TotalsRule, model.Requests[1].Messages[0].Text, StringComparison.Ordinal);
        Assert.DoesNotContain(model.Requests[1].Messages, message => message.Text.Contains(HubAnswers.TotalsReminder, StringComparison.Ordinal));
        Assert.EndsWith(HubAnswers.TotalsReminder, model.Requests[0].Messages[^1].Text, StringComparison.Ordinal);
        Assert.Contains(harness.Traces, trace => trace.Message == "The model can't call tools, so it answers from the rows it was shown.");
        Assert.Contains("Employee: only 3 of 5,000 rows were read.", harness.Output(w => w.Answer)!.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_AnotherFailureOfTheModel_IsNotTakenForNoTools()
    {
        var model = new ScriptedChatClient().Reply(_ => throw new WidgetException("The model server is busy.", "Wait."));
        var harness = Asking(model, new HrSource());

        var exception = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Equal("The model server is busy.", exception.Message);
        Assert.Single(model.Requests);
    }

    [Fact]
    public async Task Execute_WrongColumn_TheModelIsToldTheColumns()
    {
        var model = new ScriptedChatClient().Calls((HubTotals.ToolName, Call("total = sum(bonus)"))).Says("I can't tell.");
        var harness = Asking(model, new HrSource());

        await harness.RunAsync(Token);

        var call = harness.Context.ToolCalls.Single(each => each.State == ToolCallState.Failed);
        Assert.Contains("The columns are: EmpID, name, department_id, department_name, manager_EmpID, manager_name.", call.Result, StringComparison.Ordinal);
        Assert.DoesNotContain("the totals are of every row", harness.Output(w => w.Answer)!.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_NoTableThatCanBeJoined_OffersNoTotals()
    {
        var model = new ScriptedChatClient().Says("OK");
        var harness = new WidgetTestHarness<HubWidget>(null, services => services.AddSingleton<IChatClientProvider>(model))
            .Linked(TestAgents.On("Local", "llama3.2"))
            .WithInput(w => w.Brief, "How many people per department?");

        await harness.RunAsync(Token);

        Assert.Null(model.Requests[0].Options?.Tools);
    }

    [Fact]
    public async Task Totals_OneRowPerAnotherThing_JoinsFromThere()
    {
        var source = new HrSource();
        var totals = await TotalsAsync(source);

        var result = await totals.CallAsync(Inputs(Call("teams = count(id)", rowsOf: "Department")), Token);
        await totals.CallAsync(Inputs(Call("teams = count(id)", rowsOf: " department ")), Token);

        Assert.Contains("| 2 |", result.Text, StringComparison.Ordinal);
        Assert.Equal((2, 1), (totals.Answered, source.Queries.Count));
        Assert.Equal(["Department"], totals.Things);
    }

    [Fact]
    public async Task Totals_WhereAndSeveralFormulas_KeepsTheRowsFirst()
    {
        var totals = await TotalsAsync(new HrSource());

        var result = await totals.CallAsync(Inputs(Call("people = count(EmpID); count(name)\nfirst = min(EmpID)", "department_name", "manager_name = \"Elena\"")), Token);

        // A formula with no name is called by its place; Tom has no department, and his row is one group.
        Assert.False(result.Failed);
        Assert.Contains("| department_name | people | value2 | first |", result.Text, StringComparison.Ordinal);
        Assert.Contains("| Sales | 1 | 1 | 102 |", result.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Totals_NoRowMeetsTheCondition_SaysSo()
    {
        var totals = await TotalsAsync(new HrSource());

        var result = await totals.CallAsync(Inputs(Call("people = count(EmpID)", "department_name", "EmpID > 900")), Token);

        Assert.Equal("No row meets the condition.", result.Text);
    }

    [Fact]
    public async Task Totals_ConfidentialColumn_IsMaskedForTheModel()
    {
        var source = new HrSource();
        var plain = source.Tables["Employee"];
        source.Tables["Employee"] = new(plain.Name, [.. plain.Columns.Select(column => column.Name == "name" ? column with { Sensitivity = Sensitivity.Confidential } : column)], plain.Rows);
        var totals = await TotalsAsync(source);

        // A total of it, a group by it, a condition on it, a formula that reads one that reads it, and a formula made
        // to fail on one value of it: each would tell a model that asks often enough what the column holds.
        ModelCallResult[] refused =
        [
            await totals.CallAsync(Inputs(Call("names = count(name)")), Token),
            await totals.CallAsync(Inputs(Call("people = count(EmpID)", "name")), Token),
            await totals.CallAsync(Inputs(Call("people = count(EmpID)", where: "name = \"Elena\"")), Token),
            await totals.CallAsync(Inputs(Call("a = max(name)\nb = a")), Token),
            await totals.CallAsync(Inputs(Call("x = 1 / (count(name) - 3)", "department_name")), Token),
            await totals.CallAsync(Inputs(Call("people = count(EmpID)", where: "Employee.NAME <> ''")), Token),
        ];

        Assert.All(refused, result =>
        {
            Assert.True(result.Failed);
            Assert.StartsWith("name is Confidential, so the totals can't read it.", result.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("Elena", result.Text, StringComparison.Ordinal);
            Assert.DoesNotContain(SensitivityHints.Mask, result.Text, StringComparison.Ordinal);
        });
        Assert.Equal(0, totals.Answered);

        // What isn't Confidential is still totalled.
        var open = await totals.CallAsync(Inputs(Call("people = count(EmpID)", "department_name")), Token);
        Assert.False(open.Failed);
        Assert.Equal(1, totals.Answered);
    }

    [Fact]
    public async Task Execute_AnOutputThatReadsTheAnswerAsData_GetsNoNotesInItAndTheTraceSaysThem()
    {
        // The Table output reads the answer as rows: "Not everything was read" under it would be taken for content.
        var source = new HrSource { ShownRows = 5_000 };
        var model = new ScriptedChatClient().Says("""[{"department":"Sales","people":2}]""");
        var agent = TestAgents.On("Local", "llama3.2");
        var harness = new WidgetTestHarness<NeuRail.Widgets.Outputs.TableWidget>(
            w => w.Request = "People by department",
            services => services.AddSingleton<IOntologies>(new Ontologies(JoinPlanTests.Read(JoinPlanTests.Hr))).AddSingleton<IDataTableSource>(source).AddSingleton<IChatClientProvider>(model))
            .WithAgent(agent)
            .WithInput(w => w.Hub, new HubValue { Agent = agent.Name, Tables = [Employees, Departments] });

        await harness.RunAsync(Token);

        Assert.Equal(["Sales", 2m], Assert.Single(harness.Output(w => w.Table)!.Rows));
        Assert.Contains(harness.Traces, trace => trace.Message.StartsWith("Not everything was read: Department: only", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Totals_NameTheModelMadeUp_IsCutShortInTheError()
    {
        var totals = await TotalsAsync(new HrSource());
        var longName = new string('x', 5_000);

        var column = await totals.CallAsync(Inputs(Call("people = count(EmpID)", longName)), Token);
        var thing = await totals.CallAsync(Inputs(new Dictionary<string, object?> { ["formulas"] = "people = count(EmpID)", ["one_row_per"] = longName + "\u0007" }), Token);

        Assert.True(column.Failed && thing.Failed);
        Assert.DoesNotContain(new string('x', 65), column.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(new string('x', 65), thing.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Totals_ConfidentialLink_WhatIsFoundAlongItIsRefusedToo()
    {
        // Which department someone is in is Confidential (DeptID): the department's name would tell it.
        var source = new HrSource();
        var plain = source.Tables["Employee"];
        source.Tables["Employee"] = new(plain.Name, [.. plain.Columns.Select(column => column.Name == "DeptID" ? column with { Sensitivity = Sensitivity.Confidential } : column)], plain.Rows);
        var totals = await TotalsAsync(source);

        var grouped = await totals.CallAsync(Inputs(Call("n = count(EmpID)", "name, department_name")), Token);
        var asked = await totals.CallAsync(Inputs(Call("n = count(EmpID)", where: "name = \"Elena\" and department_name = \"Sales\"")), Token);
        var open = await totals.CallAsync(Inputs(Call("n = count(EmpID)", "name")), Token);

        Assert.True(grouped.Failed && asked.Failed);
        Assert.StartsWith("department_name is Confidential, so the totals can't read it.", grouped.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Sales", grouped.Text + asked.Text, StringComparison.Ordinal);
        Assert.False(open.Failed);
    }

    [Fact]
    public async Task Totals_ConfidentialIdOnTheFarSide_WhatIsFoundAlongItIsRefusedToo()
    {
        // Whose department row it is is Confidential (the department's ID): its name beside a person would tell it.
        var source = new HrSource();
        var plain = source.Tables["Department"];
        source.Tables["Department"] = new(plain.Name, [.. plain.Columns.Select(column => column.Name == "id" ? column with { Sensitivity = Sensitivity.Confidential } : column)], plain.Rows);
        var totals = await TotalsAsync(source);

        var grouped = await totals.CallAsync(Inputs(Call("n = count(EmpID)", "name, department_name")), Token);

        Assert.True(grouped.Failed);
        Assert.StartsWith("department_name is Confidential, so the totals can't read it.", grouped.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Totals_ALinkFindsSeveralRows_TheResultAndTheAnswerSaySo()
    {
        // Two departments share the ID 1: Elena and Priya are there twice, and a count of people would be too high.
        var source = new HrSource();
        source.Tables["Department"] = new("Department", source.Tables["Department"].Columns, [[1m, "Sales", "OSL"], [1m, "Sales North", "ROM"], [2m, "Pay", "ROM"]]);
        var totals = await TotalsAsync(source);

        var result = await totals.CallAsync(Inputs(Call("people = count(EmpID)")), Token);

        Assert.Contains("| 5 |", result.Text, StringComparison.Ordinal);
        Assert.Contains("Mind: 2 Employee rows have a department that several Department rows share", result.Text, StringComparison.Ordinal);
        Assert.StartsWith("2 Employee rows have a department that several Department rows share", Assert.Single(totals.Notes), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_ALinkedTableWasCutForTheTotals_TheAnswerDoesntSayEveryRow()
    {
        // Department is cut where every row was asked for: a match may be missing, so "of every row" would be a lie.
        var source = new HrSource { ShownRows = 5_000, CutThing = "Department" };
        var model = new ScriptedChatClient().Calls((HubTotals.ToolName, Call("people = count(EmpID)", "department_name"))).Says("Two in Sales.");
        var harness = Asking(model, source);

        await harness.RunAsync(Token);

        var answer = harness.Output(w => w.Answer)!.Text;
        Assert.Contains("of Department were read, so a match may be missing.", answer, StringComparison.Ordinal);
        Assert.DoesNotContain("the totals are of every row", answer, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_AgentWithAToolNamedTotals_KeepsItsOwn()
    {
        var source = new HrSource { ShownRows = 5_000 };
        var model = new ScriptedChatClient().Says("About two.");
        var harness = Joining(source, services => services.AddSingleton<IChatClientProvider>(model))
            .Linked(TestAgents.On("Local", "llama3.2") with { Tools = ["Totals"] })
            .WithInput(w => w.Brief, "How many employees are in each department?");

        // The agent's own tool isn't in this workspace, which is its own failure; what matters is that NeuRail's isn't offered beside it.
        await Assert.ThrowsAnyAsync<WidgetException>(() => harness.RunAsync(Token));
        Assert.DoesNotContain(harness.Traces, trace => trace.Message.StartsWith("The agent can ask NeuRail for totals", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("", null, "No formula was given.")]
    [InlineData("a=1;b=1;c=1;d=1;e=1;f=1;g=1;h=1;i=1;j=1;k=1", null, "At most 10 formulas fit in one call.")]
    [InlineData("people = count(EmpID)", "no such column!", "\"no such column!\" isn't a column.")]
    [InlineData("people = count(", null, null)]
    public async Task Totals_BadCall_IsAnErrorTheModelCanRead(string formulas, string? groupBy, string? message)
    {
        var totals = await TotalsAsync(new HrSource());

        var result = await totals.CallAsync(Inputs(Call(formulas, groupBy)), Token);

        Assert.True(result.Failed);
        Assert.Equal(0, totals.Answered);
        if (message is not null)
        {
            Assert.StartsWith(message, result.Text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Totals_UnknownThing_IsAnErrorThatNamesTheThings()
    {
        var totals = await TotalsAsync(new HrSource());

        var result = await totals.CallAsync(Inputs(Call("n = count(id)", rowsOf: "Planet")), Token);

        Assert.True(result.Failed);
        Assert.Contains("write one of: Department, Employee.", result.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Totals_ReadsNothingAndChangesNothing()
    {
        var source = new HrSource();
        var totals = await TotalsAsync(source);

        Assert.Empty(source.Queries);
        Assert.True(totals.OnlyReads);
        Assert.False(totals.MayUseNetwork);
        Assert.Equal(["formulas", "group_by", "where", "one_row_per"], totals.Inputs.Select(input => input.Name));
        Assert.Equal(["group_by", "one_row_per", "where"], totals.Optional.Order(StringComparer.Ordinal));
    }

    private static IReadOnlyDictionary<string, string> Inputs(Dictionary<string, object?> call) => call.ToDictionary(input => input.Key, input => (string)input.Value!);

    // A source whose Employee table has this many rows, each read cut: 5,000 in the source.
    private static HrSource Many(int people)
    {
        var source = new HrSource { ShownRows = 5_000 };
        var few = source.Tables["Employee"];
        source.Tables["Employee"] = new(few.Name, few.Columns, [.. Enumerable.Range(1, people).Select(n => new object?[] { (decimal)n, $"Person {n}", 1m, null })]);
        return source;
    }

    private static WidgetException NoTools()
    {
        var exception = new WidgetException("The model \"llama3.2\" of \"Local\" can't call tools.", "Pick one that can.");
        exception.Data[CallLoop.NoToolsMark] = true;
        return exception;
    }

    private static async Task<HubTotals> TotalsAsync(HrSource source)
    {
        var harness = Joining(source);
        var hub = new HubValue { Tables = [Employees, Departments] };
        return (await HubTables.TotalsAsync(harness.Context, hub, Token))!;
    }

    private static WidgetTestHarness<HubWidget> Joining(HrSource source, Action<IServiceCollection>? configure = null) =>
        new WidgetTestHarness<HubWidget>(
            null,
            services =>
            {
                services.AddSingleton<IOntologies>(new Ontologies(JoinPlanTests.Read(JoinPlanTests.Hr))).AddSingleton<IDataTableSource>(source);
                configure?.Invoke(services);
            })
            .WithInput(w => w.Tables, Employees)
            .WithInput(w => w.Tables, Departments);

    private static WidgetTestHarness<HubWidget> Asking(ScriptedChatClient model, HrSource source) =>
        Joining(source, services => services.AddSingleton<IChatClientProvider>(model))
            .Linked(TestAgents.On("Local", "llama3.2"))
            .WithInput(w => w.Brief, "How many employees are in each department?");

    // Reads as the real source does under the ontology: each thing's confirmed columns, in their order.
    private sealed class HrSource : IDataTableSource
    {
        public Dictionary<string, Table> Tables { get; } = JoinedRowsTests.Tables();

        public List<DataTableQuery> Queries { get; } = [];

        // When set, a read of the rows shown to the model says it was cut, with this many rows in the source.
        public long? ShownRows { get; init; }

        // When set, a read of every row says it was cut too.
        public long? AllRows { get; init; }

        // When set, only this thing's read of every row says it was cut.
        public string? CutThing { get; init; }

        public Task<Table> ReadAsync(DataTableQuery query, CancellationToken cancellationToken)
        {
            Queries.Add(query);
            var read = Tables[query.Thing!];
            var total = query.MaxRows != TableLimits.MaxRows ? ShownRows : CutThing is null ? AllRows : CutThing == query.Thing ? 20_000 : null;
            return Task.FromResult(new Table(read.Name, read.Columns, read.Rows) { Truncated = total is not null, TotalRows = total });
        }
    }

    private sealed class Ontologies(params OntologyDocument[] documents) : IOntologies
    {
        public Task<OntologyDocument?> FindAsync(string name, CancellationToken cancellationToken) =>
            Task.FromResult(documents.FirstOrDefault(document => string.Equals(document.Name, name, StringComparison.OrdinalIgnoreCase)));
    }
}
