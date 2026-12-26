using System.Net;
using System.Net.Http.Json;
using NeuRail.Core.References;
using NeuRail.Core.Variables;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Web.Api;
using NeuRail.Web.Client.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Web.Tests.Api;

/// <summary>
/// The variable endpoints (R1.38, owner decision Q18): static and runtime variables with inferred types, unique names
/// whatever their case, a list with search and pages, and the projects that use a variable.
/// </summary>
public sealed class VariableApiTests : IAsyncLifetime
{
    private readonly NeuRailAppFactory _factory = new();
    private HttpClient _client = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _client = await _factory.SignedInClientAsync("ada@neurail.test");

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task Create_Static_Returns201WithTheValueAndItsType()
    {
        var response = await _client.PostAsJsonAsync("api/v1/variables", new VariableInputDto("Count", VariableKind.Static, "42"), Ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var variable = (await response.Content.ReadFromJsonAsync<VariableDto>(Ct))!;
        Assert.Equal(("Count", VariableKind.Static, "42", VariableType.Number), (variable.Name, variable.Kind, variable.Value, variable.Type));
        Assert.Equal($"/api/v1/variables/{variable.Id}", response.Headers.Location?.OriginalString);
        Assert.Equal(DateTimeKind.Utc, variable.UpdatedAt.Kind);
    }

    [Fact]
    public async Task Create_StaticWithoutValue_StoresAnEmptyText()
    {
        var variable = await CreateAsync("Empty", VariableKind.Static, null);

        Assert.Equal((string.Empty, VariableType.Text), (variable.Value, variable.Type));
    }

    [Fact]
    public async Task Create_Runtime_HasNoValueAndNoType()
    {
        var variable = await CreateAsync("Answer", VariableKind.Runtime, null);

        Assert.Equal((VariableKind.Runtime, (string?)null, (VariableType?)null), (variable.Kind, variable.Value, variable.Type));
    }

    [Fact]
    public async Task Create_RuntimeWithAValue_Is400()
    {
        var response = await _client.PostAsJsonAsync("api/v1/variables", new VariableInputDto("Answer", VariableKind.Runtime, "x"), Ct);

        await ProjectApiTests.AssertProblemAsync(response, "value");
    }

    [Theory]
    [InlineData("")]
    [InlineData("1st")]
    [InlineData("has space")]
    [InlineData(" Padded")]
    [InlineData("Näme")]
    public async Task Create_InvalidName_Is400(string name)
    {
        var response = await _client.PostAsJsonAsync("api/v1/variables", new VariableInputDto(name, VariableKind.Static, "x"), Ct);

        await ProjectApiTests.AssertProblemAsync(response, "name");
    }

    [Fact]
    public async Task Create_NameTooLong_Is400()
    {
        var response = await _client.PostAsJsonAsync("api/v1/variables", new VariableInputDto(new string('a', 65), VariableKind.Static, "x"), Ct);

        await ProjectApiTests.AssertProblemAsync(response, "name");
    }

    [Fact]
    public async Task Create_NameInUseInAnotherCase_Is400AndKeepsOne()
    {
        await CreateAsync("Audience", VariableKind.Static, "World");

        var response = await _client.PostAsJsonAsync("api/v1/variables", new VariableInputDto("AUDIENCE", VariableKind.Static, "x"), Ct);

        var errors = await ProjectApiTests.AssertProblemAsync(response, "name");
        Assert.Contains("already exists", errors.GetProperty("name")[0].GetString(), StringComparison.Ordinal);
        Assert.Equal(1, (await ListAsync()).Total);
    }

    [Fact]
    public async Task Create_SameNameInAnotherWorkspace_IsAllowed()
    {
        var other = await _factory.SignedInClientAsync("bob@neurail.test");
        await CreateAsync("Audience", VariableKind.Static, "World");

        var response = await other.PostAsJsonAsync("api/v1/variables", new VariableInputDto("Audience", VariableKind.Static, "Bob"), Ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task Create_ValueTooLong_Is400()
    {
        var response = await _client.PostAsJsonAsync("api/v1/variables", new VariableInputDto("Long", VariableKind.Static, new string('x', Variable.MaxValueLength + 1)), Ct);

        await ProjectApiTests.AssertProblemAsync(response, "value");
    }

    [Theory]
    [InlineData("Hi $var:Audience")]
    [InlineData("costs $VAR:")]
    [InlineData("Bearer $api:OpenAIKey")]
    public async Task Create_ValueWithTheReservedSign_Is400(string value)
    {
        var response = await _client.PostAsJsonAsync("api/v1/variables", new VariableInputDto("Greeting", VariableKind.Static, value), Ct);

        await ProjectApiTests.AssertProblemAsync(response, "value");
    }

    [Fact]
    public async Task Create_UnknownKind_Is400()
    {
        var response = await _client.PostAsJsonAsync("api/v1/variables", new { name = "X", kind = 7, value = "x" }, Ct);

        await ProjectApiTests.AssertProblemAsync(response, "kind");
    }

    [Fact]
    public async Task Update_StaticToRuntime_DropsTheValue()
    {
        var created = await CreateAsync("Audience", VariableKind.Static, "World");

        var response = await _client.PutAsJsonAsync($"api/v1/variables/{created.Id}", new VariableInputDto("Reader", VariableKind.Runtime, null), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var stored = (await _client.GetFromJsonAsync<VariableDto>($"api/v1/variables/{created.Id}", Ct))!;
        Assert.Equal(("Reader", VariableKind.Runtime, (string?)null), (stored.Name, stored.Kind, stored.Value));
    }

    [Fact]
    public async Task Update_OwnNameInAnotherCase_IsAllowed()
    {
        var created = await CreateAsync("audience", VariableKind.Static, "World");

        var response = await _client.PutAsJsonAsync($"api/v1/variables/{created.Id}", new VariableInputDto("Audience", VariableKind.Static, "true"), Ct);

        var variable = (await response.Content.ReadFromJsonAsync<VariableDto>(Ct))!;
        Assert.Equal(("Audience", VariableType.YesNo), (variable.Name, variable.Type));
    }

    [Fact]
    public async Task Update_ToAnotherVariablesName_Is400()
    {
        await CreateAsync("Audience", VariableKind.Static, "World");
        var tone = await CreateAsync("Tone", VariableKind.Static, "Warm");

        var response = await _client.PutAsJsonAsync($"api/v1/variables/{tone.Id}", new VariableInputDto("audience", VariableKind.Static, "x"), Ct);

        await ProjectApiTests.AssertProblemAsync(response, "name");
    }

    [Fact]
    public async Task Update_Missing_Is404()
    {
        var response = await _client.PutAsJsonAsync($"api/v1/variables/{Guid.NewGuid()}", new VariableInputDto("X", VariableKind.Static, "x"), Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Get_Missing_Is404()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"api/v1/variables/{Guid.NewGuid()}", Ct)).StatusCode);
    }

    [Fact]
    public async Task Delete_Existing_RemovesItAndAudits()
    {
        var created = await CreateAsync("Doomed", VariableKind.Static, "x");

        var response = await _client.DeleteAsync($"api/v1/variables/{created.Id}", Ct);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"api/v1/variables/{created.Id}", Ct)).StatusCode);
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
        Assert.True(await db.AuditEvents.IgnoreQueryFilters().AnyAsync(row => row.Type == AuditEventTypes.VariableDeleted && row.Subject == "Doomed", Ct));
    }

    [Fact]
    public async Task Delete_Missing_Is404()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await _client.DeleteAsync($"api/v1/variables/{Guid.NewGuid()}", Ct)).StatusCode);
    }

    [Fact]
    public async Task List_ByNameIgnoringCase_WithPages()
    {
        foreach (var name in new[] { "beta", "Alpha", "gamma" })
        {
            await CreateAsync(name, VariableKind.Static, "x");
        }

        var first = await ListAsync("?page=1&pageSize=2");
        var second = await ListAsync("?page=2&pageSize=2");

        Assert.Equal(["Alpha", "beta"], first.Items.Select(variable => variable.Name));
        Assert.Equal((3, 1, 2), (first.Total, first.Page, first.PageSize));
        Assert.Equal(["gamma"], second.Items.Select(variable => variable.Name));
    }

    [Fact]
    public async Task List_PagePastTheEnd_ServesTheLastPage()
    {
        await CreateAsync("Only", VariableKind.Static, "x");

        var page = await ListAsync("?page=5&pageSize=6");

        Assert.Equal((1, "Only"), (page.Page, Assert.Single(page.Items).Name));
    }

    [Theory]
    [InlineData("aud", "Audience")]
    [InlineData("WORLD", "Audience")]
    [InlineData("warm", "Tone")]
    public async Task List_Search_MatchesNameOrValue(string search, string expected)
    {
        await CreateAsync("Audience", VariableKind.Static, "World");
        await CreateAsync("Tone", VariableKind.Static, "Warm");
        await CreateAsync("Answer", VariableKind.Runtime, null);

        var page = await ListAsync($"?search={search}");

        Assert.Equal(expected, Assert.Single(page.Items).Name);
    }

    [Theory]
    [InlineData("?page=0")]
    [InlineData("?pageSize=0")]
    [InlineData("?pageSize=101")]
    public async Task List_BadPaging_Is400(string query)
    {
        var response = await _client.GetAsync($"api/v1/variables{query}", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Usage_ProjectsReferringToTheVariable_AreNamedInOrder()
    {
        var audience = await CreateAsync("Audience", VariableKind.Static, "World");
        var zeta = await NeuRailAppFactory.CreateProjectAsync(_client, "Zeta");
        var alpha = await NeuRailAppFactory.CreateProjectAsync(_client, "alpha");
        var other = await NeuRailAppFactory.CreateProjectAsync(_client, "Other");
        await SetMainWorkflowAsync(zeta, Workflow("Hello $var:audience!"));
        await SetMainWorkflowAsync(alpha, Workflow("$var:Audience"));
        await SetMainWorkflowAsync(other, Workflow("$var:Audiences and audience"));

        var usage = await _client.GetFromJsonAsync<UsageDto>($"api/v1/variables/{audience.Id}/usage", Ct);

        Assert.Equal(["alpha", "Zeta"], usage!.Projects);
    }

    [Fact]
    public async Task Usage_Unused_IsEmpty()
    {
        var audience = await CreateAsync("Audience", VariableKind.Static, "World");
        await NeuRailAppFactory.CreateProjectAsync(_client, "Plain");

        var usage = await _client.GetFromJsonAsync<UsageDto>($"api/v1/variables/{audience.Id}/usage", Ct);

        Assert.Empty(usage!.Projects);
    }

    [Fact]
    public async Task Usage_AnotherWorkspacesWorkflow_IsNotNamed()
    {
        var other = await _factory.SignedInClientAsync("bob@neurail.test");
        var audience = await CreateAsync("Audience", VariableKind.Static, "World");
        var mine = await NeuRailAppFactory.CreateProjectAsync(_client, "Mine");
        var theirs = await NeuRailAppFactory.CreateProjectAsync(other, "Theirs");
        await SetMainWorkflowAsync(mine, Workflow("$var:Audience"));
        await SetMainWorkflowAsync(theirs, Workflow("$var:Audience"));

        var usage = await _client.GetFromJsonAsync<UsageDto>($"api/v1/variables/{audience.Id}/usage", Ct);

        Assert.Equal(["Mine"], usage!.Projects);
    }

    [Fact]
    public void RefersTo_DeeperThanTheJsonLimit_MayRefer()
    {
        // JsonDocument stops at 64 levels; a document it can't read counts as referring, so the delete warning shows.
        var document = string.Concat(Enumerable.Repeat("{\"a\":", 70)) + "\"$var:Other\"" + new string('}', 70);

        Assert.True(ReferenceUsage.RefersTo(document, ReferenceSyntax.Variable, "Audience"));
    }

    [Fact]
    public async Task Usage_Missing_Is404()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"api/v1/variables/{Guid.NewGuid()}/usage", Ct)).StatusCode);
    }

    [Theory]
    [InlineData("{\"nodes\":[{\"properties\":{\"text\":\"Hi $var:Audience\"}}]}", true)]
    [InlineData("{\"nodes\":[{\"properties\":{\"text\":\"Hi\"}}], \"note\":\"$var:Tone\"}", false)]
    [InlineData("{\"name\":\"$var:Audience is in a key's value\"}", true)]
    [InlineData("{\"$var:Audience\":1}", false)]
    [InlineData("not json $var:Audience", true)]
    [InlineData("{\"plain\":\"text\"}", false)]
    [InlineData("{\"rows\":[{\"name\":\"audience\",\"from\":\"workspace\"}]}", true)]
    [InlineData("{\"rows\":[{\"name\":\"Audience\",\"from\":\"project\"}], \"note\":\"workspace\"}", false)]
    public void RefersTo_LooksAtTextValuesOnly(string document, bool expected)
    {
        Assert.Equal(expected, ReferenceUsage.RefersTo(document, ReferenceSyntax.Variable, "Audience"));
    }

    private static string Workflow(string text) =>
        "{\"id\":\"main\",\"name\":\"Main\",\"nodes\":[{\"id\":\"n1\",\"type\":\"flowchemy.text-input\",\"properties\":{\"text\":\"" + text + "\"}}],\"links\":[]}";

    private async Task<VariableDto> CreateAsync(string name, VariableKind kind, string? value)
    {
        var response = await _client.PostAsJsonAsync("api/v1/variables", new VariableInputDto(name, kind, value), Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<VariableDto>(Ct))!;
    }

    private async Task<VariablePageDto> ListAsync(string query = "") =>
        (await _client.GetFromJsonAsync<VariablePageDto>($"api/v1/variables{query}", Ct))!;

    private Task SetMainWorkflowAsync(Guid projectId, string document) => _factory.SetWorkflowDocumentAsync(projectId, document);
}
