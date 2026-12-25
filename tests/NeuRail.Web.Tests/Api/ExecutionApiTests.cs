using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Widgets;
using NeuRail.Core.Serialization;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.TestKit;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Runs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Web.Tests.Api;

/// <summary>Executions (R1.41, demo step 17): every run is stored, listed, opened, deleted and capped per workspace.</summary>
public sealed class ExecutionApiTests : IAsyncLifetime
{
    private readonly NeuRailAppFactory _factory = new() { ImportBytes = 64 * 1024, MaxRunsPerWorkspace = 3 };
    private HttpClient _client = null!;
    private Guid _projectId;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static WorkflowDocument HelloWorld { get; } = ProjectSerializer.Read(Fixtures.Read(Fixtures.HelloWorld)).Project!.Workflows[0];

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        _client = await _factory.SignedInClientAsync("ada@neurail.test");
        _projectId = await NeuRailAppFactory.CreateProjectAsync(_client, "Hello World");
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task Run_Succeeded_IsStoredWithItsEventsAndLabels()
    {
        await _client.PostAsJsonAsync("api/v1/credentials", CredentialApiTests.Echo("Local Ollama"), Ct);
        await RunAsync(new RunRequestDto(HelloWorld));

        var page = await _client.GetFromJsonAsync<RunPageDto>("api/v1/runs", Ct);

        var run = Assert.Single(page!.Items);
        Assert.Equal((_projectId, "Hello World", "main", RunStatus.Succeeded, (string?)null), (run.ProjectId, run.ProjectName, run.WorkflowId, run.Status, run.TargetWidgetId));
        var detail = await _client.GetFromJsonAsync<RunDetailDto>($"api/v1/runs/{run.Id}", Ct);
        Assert.Equal(["name", "greeting", "llm", "result"], detail!.Events.OfType<WidgetSucceeded>().Select(step => step.WidgetId));
        Assert.Equal(HelloWorld.Widgets.Count, detail.Labels.Count);
        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(detail.Events[^1]).Status);
    }

    [Fact]
    public async Task Run_RefusedBeforeItStarts_IsStoredAsFailedWithTheFirstError()
    {
        await RunAsync(new RunRequestDto(HelloWorld, TargetWidgetId: "llm"));

        var run = Assert.Single((await _client.GetFromJsonAsync<RunPageDto>("api/v1/runs", Ct))!.Items);

        Assert.Equal((RunStatus.Failed, "llm"), (run.Status, run.TargetWidgetId));
        Assert.False(string.IsNullOrEmpty(run.Message));
    }

    [Fact]
    public async Task Run_PastTheCap_DeletesTheOldestRuns()
    {
        for (var i = 0; i < 5; i++)
        {
            await RunAsync(new RunRequestDto(HelloWorld));
        }

        var page = await _client.GetFromJsonAsync<RunPageDto>("api/v1/runs", Ct);

        Assert.Equal(3, page!.Total);
    }

    [Fact]
    public async Task List_Filters_ByProjectStatusAndPage()
    {
        var other = await NeuRailAppFactory.CreateProjectAsync(_client, "Other");
        await RunAsync(new RunRequestDto(HelloWorld), other);
        await _client.PostAsJsonAsync("api/v1/credentials", CredentialApiTests.Echo("Local Ollama"), Ct);
        await RunAsync(new RunRequestDto(HelloWorld));

        var mine = await _client.GetFromJsonAsync<RunPageDto>($"api/v1/runs?projectId={_projectId}", Ct);
        var failed = await _client.GetFromJsonAsync<RunPageDto>($"api/v1/runs?status={(int)RunStatus.Failed}", Ct);
        var second = await _client.GetFromJsonAsync<RunPageDto>("api/v1/runs?page=2&pageSize=1", Ct);

        Assert.Equal(_projectId, Assert.Single(mine!.Items).ProjectId);
        Assert.All(failed!.Items, run => Assert.Equal(RunStatus.Failed, run.Status));
        Assert.Equal((2, 2, 1), (second!.Total, second.Page, second.Items.Count));
    }

    [Fact]
    public async Task List_WorkflowIdTooLong_Is400()
    {
        var response = await _client.GetAsync($"api/v1/runs?workflowId={new string('a', 65)}", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Delete_OneRun_RemovesOnlyIt()
    {
        await RunAsync(new RunRequestDto(HelloWorld));
        await RunAsync(new RunRequestDto(HelloWorld));
        var runs = (await _client.GetFromJsonAsync<RunPageDto>("api/v1/runs", Ct))!.Items;

        var deleted = await _client.DeleteAsync($"api/v1/runs/{runs[0].Id}", Ct);
        var again = await _client.DeleteAsync($"api/v1/runs/{runs[0].Id}", Ct);

        Assert.Equal((HttpStatusCode.NoContent, HttpStatusCode.NotFound), (deleted.StatusCode, again.StatusCode));
        Assert.Equal(runs[1].Id, Assert.Single((await _client.GetFromJsonAsync<RunPageDto>("api/v1/runs", Ct))!.Items).Id);
    }

    [Fact]
    public async Task DeleteOlder_BeforeADate_DeletesTheRunsThatStartedEarlier()
    {
        await RunAsync(new RunRequestDto(HelloWorld));

        var none = await _client.DeleteAsync("api/v1/runs?before=2000-01-01T00:00:00Z", Ct);
        var all = await _client.DeleteAsync($"api/v1/runs?before={DateTime.UtcNow.AddDays(1):O}&projectId={_projectId}", Ct);
        var missing = await _client.DeleteAsync("api/v1/runs", Ct);

        Assert.Equal(0, (await none.Content.ReadFromJsonAsync<RunsDeletedDto>(Ct))!.Deleted);
        Assert.Equal(1, (await all.Content.ReadFromJsonAsync<RunsDeletedDto>(Ct))!.Deleted);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
    }

    [Fact]
    public async Task Delete_OneRunOrOlderRuns_IsAuditedWithTheCount()
    {
        await RunAsync(new RunRequestDto(HelloWorld));
        await RunAsync(new RunRequestDto(HelloWorld));
        var runs = (await _client.GetFromJsonAsync<RunPageDto>("api/v1/runs", Ct))!.Items;

        await _client.DeleteAsync($"api/v1/runs/{runs[0].Id}", Ct);
        await _client.DeleteAsync($"api/v1/runs/{runs[0].Id}", Ct);
        await _client.DeleteAsync($"api/v1/runs?before={DateTime.UtcNow.AddDays(1):O}", Ct);
        await _client.DeleteAsync("api/v1/runs?before=2000-01-01T00:00:00Z", Ct);

        var audits = await AuditsAsync(AuditEventTypes.RunsDeleted);
        Assert.Equal(2, audits.Count);
        Assert.Contains(audits, entry => entry.Subject == $"1 run ({runs[0].Id})");
        Assert.Contains(audits, entry => entry.Subject!.StartsWith("1 run(s) started before ", StringComparison.Ordinal));
        Assert.All(audits, entry => Assert.NotNull(entry.UserId));
    }

    [Fact]
    public async Task Runs_OfAnotherWorkspace_AreNotFound()
    {
        await RunAsync(new RunRequestDto(HelloWorld));
        var id = Assert.Single((await _client.GetFromJsonAsync<RunPageDto>("api/v1/runs", Ct))!.Items).Id;
        var other = await _factory.SignedInClientAsync("bob@neurail.test");

        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"api/v1/runs/{id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync($"api/v1/runs/{id}", Ct)).StatusCode);
        Assert.Equal(0, (await other.GetFromJsonAsync<RunPageDto>("api/v1/runs", Ct))!.Total);
        var older = await other.DeleteAsync($"api/v1/runs?before={DateTime.UtcNow.AddDays(1):O}", Ct);
        Assert.Equal(0, (await older.Content.ReadFromJsonAsync<RunsDeletedDto>(Ct))!.Deleted);
        Assert.Single((await _client.GetFromJsonAsync<RunPageDto>("api/v1/runs", Ct))!.Items);
    }

    [Fact]
    public async Task Delete_WithoutAntiforgeryToken_Is400()
    {
        await RunAsync(new RunRequestDto(HelloWorld));
        var id = Assert.Single((await _client.GetFromJsonAsync<RunPageDto>("api/v1/runs", Ct))!.Items).Id;
        _client.DefaultRequestHeaders.Remove(NeuRailAppFactory.AntiforgeryHeader);

        var response = await _client.DeleteAsync($"api/v1/runs/{id}", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Project_Deleted_DeletesItsRuns()
    {
        await RunAsync(new RunRequestDto(HelloWorld));

        await _client.DeleteAsync($"api/v1/projects/{_projectId}", Ct);

        await using var scope = _factory.Services.CreateAsyncScope();
        Assert.Equal(0, await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().Runs.IgnoreQueryFilters().CountAsync(Ct));
    }

    [Fact]
    public void Serialize_OverTheLimit_ShortensPreviewsUntilItFits()
    {
        var text = new string('x', 10_000);
        RunEvent[] events =
        [
            new WidgetSucceeded("llm", [new OutputPreview("response", "text", text)], 1),
            new ResultPublished("llm", "Result", "text", text),
        ];

        var full = RunHistory.Serialize(events, int.MaxValue);
        var shortened = RunHistory.Serialize(events, 12_000);
        var shortest = RunHistory.Serialize(events, 1_000);

        Assert.Contains(text, full, StringComparison.Ordinal);
        Assert.InRange(shortened.Length, 8_000, 12_000);
        Assert.DoesNotContain("xxxx", shortest, StringComparison.Ordinal);
        Assert.Equal(2, JsonSerializer.Deserialize<RunEvent[]>(shortest, JsonSerializerOptions.Web)!.Length);
    }

    [Fact]
    public void Serialize_ToolCalls_AreShortenedButKeepTheToolsName()
    {
        var text = new string('w', 10_000);
        var call = new Core.Widgets.ToolCallEntry("1", "add_note", Core.Widgets.ToolCallState.Succeeded) { Inputs = new Dictionary<string, string> { ["text"] = text }, Result = text };
        RunEvent[] events = [new ToolCallReported("agent", call)];

        var json = RunHistory.Serialize(events, 2_000);

        var stored = Assert.IsType<ToolCallReported>(Assert.Single(JsonSerializer.Deserialize<RunEvent[]>(json, JsonSerializerOptions.Web)!)).Call;
        Assert.Equal(("add_note", true, true), (stored.Tool, stored.Inputs["text"].EndsWith('…'), stored.Result!.EndsWith('…')));
        Assert.InRange(stored.Result.Length, 1, 1_000);
    }

    [Fact]
    public void Serialize_TooLargeEvenWithoutPreviews_KeepsOnlyHowTheRunEnded()
    {
        RunEvent[] events =
        [
            .. Enumerable.Range(0, 200).Select(i => (RunEvent)new WidgetFailed($"step-{i}", new string('m', 200), null)),
            new RunCompleted(RunStatus.Failed, [Core.Validation.ValidationIssue.Error("x", new string('i', 200), null)], 5),
        ];

        var json = RunHistory.Serialize(events, 1_000);

        var completed = Assert.IsType<RunCompleted>(Assert.Single(JsonSerializer.Deserialize<RunEvent[]>(json, JsonSerializerOptions.Web)!));
        Assert.Equal((RunStatus.Failed, 0), (completed.Status, completed.Issues.Count));
    }

    [Fact]
    public void Serialize_StructuredResultAndInputs_AreShortenedToo()
    {
        var text = new string('y', 10_000);
        RunEvent[] events =
        [
            new WidgetSucceeded("llm", [], 1) { Inputs = [new InputPreview("prompt", null, "a", "text", "text", text.Length, text)] },
            new ResultPublished("llm", "Table", "table", JsonSerializer.SerializeToElement(new { rows = text })),
        ];

        var json = RunHistory.Serialize(events, 2_000);

        Assert.DoesNotContain(new string('y', 600), json, StringComparison.Ordinal);
        var stored = JsonSerializer.Deserialize<RunEvent[]>(json, JsonSerializerOptions.Web)!;
        Assert.EndsWith("…", Assert.IsType<WidgetSucceeded>(stored[0]).Inputs[0].Text, StringComparison.Ordinal);
        Assert.EndsWith("…", ((JsonElement)Assert.IsType<ResultPublished>(stored[1]).Value!).GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Serialize_TraceDetails_AreShortenedAndDroppedLast()
    {
        var context = new string('z', 8_000);
        RunEvent[] events =
        [
            .. Enumerable.Range(0, 5).Select(i => (RunEvent)new TraceRaised("chat", TraceEntry.Create(TraceKind.Info, $"Context pack {i}.", new Dictionary<string, string> { ["context"] = context }))),
            new RunCompleted(RunStatus.Succeeded, [], 5),
        ];

        var shortened = JsonSerializer.Deserialize<RunEvent[]>(RunHistory.Serialize(events, 30_000), JsonSerializerOptions.Web)!;
        var dropped = JsonSerializer.Deserialize<RunEvent[]>(RunHistory.Serialize(events, 2_000), JsonSerializerOptions.Web)!;

        // The trace lines survive; only their details get shorter, then go.
        Assert.Equal(6, shortened.Length);
        Assert.All(shortened.OfType<TraceRaised>(), trace => Assert.Equal(4_001, trace.Entry.Details!["context"].Length));
        Assert.Equal(6, dropped.Length);
        Assert.All(dropped.OfType<TraceRaised>(), trace => Assert.Null(trace.Entry.Details));
        Assert.Equal("Context pack 4.", dropped.OfType<TraceRaised>().Last().Entry.Message);
    }

    private async Task<List<AuditEvent>> AuditsAsync(string type)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().AuditEvents.IgnoreQueryFilters().Where(entry => entry.Type == type).ToListAsync(Ct);
    }

    private async Task RunAsync(RunRequestDto request, Guid? projectId = null)
    {
        var response = await _client.PostAsJsonAsync($"api/v1/projects/{projectId ?? _projectId}/workflows/main/runs", request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        // Reading the whole stream lets the run end, which is when it is stored.
        await response.Content.ReadAsStringAsync(Ct);
    }
}
