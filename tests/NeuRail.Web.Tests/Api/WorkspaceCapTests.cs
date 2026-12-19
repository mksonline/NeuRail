using System.Net.Http.Json;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Workspaces;
using NeuRail.Web.Api;
using NeuRail.Web.Client.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StoreKind = NeuRail.Infrastructure.Data.DocumentStoreKind;

namespace NeuRail.Web.Tests.Api;

/// <summary>
/// The per-workspace caps of the lists served from memory (projects, variables, API keys, document stores), and the
/// unique-name save that turns a lost race for a name into the same problem as the name check's.
/// </summary>
public sealed class WorkspaceCapTests : IAsyncLifetime
{
    private const string Email = "ada@neurail.test";

    private readonly NeuRailAppFactory _factory = new();
    private HttpClient _client = null!;
    private Guid _workspaceId;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _client = await _factory.SignedInClientAsync(Email);
        await using var scope = _factory.Services.CreateAsyncScope();
        _workspaceId = await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().Users
            .Where(user => user.Email == Email).Select(user => user.WorkspaceId).SingleAsync(Ct);
    }

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task CreateProject_AtTheCap_Is400()
    {
        await FillAsync(ProjectEndpoints.MaxPerWorkspace, i => new Project { Id = Guid.NewGuid(), Name = $"P{i}" });

        var response = await _client.PostAsJsonAsync("api/v1/projects", new ProjectInputDto("One more", null), Ct);

        await AssertCapAsync(response, $"at most {ProjectEndpoints.MaxPerWorkspace} projects");
    }

    [Fact]
    public async Task CreateVariable_AtTheCap_Is400()
    {
        await FillAsync(VariableEndpoints.MaxPerWorkspace, i => new Variable { Id = Guid.NewGuid(), Name = $"V{i}", Value = "x" });

        var response = await _client.PostAsJsonAsync("api/v1/variables", new VariableInputDto("OneMore", VariableKind.Static, "x"), Ct);

        await AssertCapAsync(response, $"at most {VariableEndpoints.MaxPerWorkspace} variables");
    }

    [Fact]
    public async Task CreateApiKey_AtTheCap_Is400()
    {
        await FillAsync(ApiKeyEndpoints.MaxPerWorkspace, i => new ApiKey { Id = Guid.NewGuid(), Name = $"K{i}", ProtectedValue = "protected" });

        var response = await _client.PostAsJsonAsync("api/v1/api-keys", new ApiKeyCreateDto("OneMore", null, "sk-test", "api.example.com"), Ct);

        await AssertCapAsync(response, $"at most {ApiKeyEndpoints.MaxPerWorkspace} API keys");
    }

    [Fact]
    public async Task CreateDocumentStore_AtTheCap_Is400()
    {
        await FillAsync(DocumentStoreEndpoints.MaxPerWorkspace, i => new DocumentStore { Id = Guid.NewGuid(), Name = $"S{i}", Kind = StoreKind.Local, Root = "Documents" });

        var response = await _client.PostAsJsonAsync(
            "api/v1/document-stores", new DocumentStoreInputDto("OneMore", null, Client.Api.DocumentStoreKind.Local, "Documents", null, false, false, null), Ct);

        await AssertCapAsync(response, $"at most {DocumentStoreEndpoints.MaxPerWorkspace} document stores");
    }

    [Theory]
    [InlineData("variable")]
    [InlineData("apiKey")]
    [InlineData("store")]
    public async Task UniqueNamesSave_AnotherSaveTookTheNameFirst_IsTheNameProblem(string kind)
    {
        // Both requests passed the name check; the other one saves first, in another case.
        await using var scope = _factory.Services.CreateAsyncScope();
        var options = scope.ServiceProvider.GetRequiredService<DbContextOptions<NeuRailDbContext>>();
        await using var winner = new NeuRailDbContext(options, new FixedWorkspaceContext(_workspaceId));
        await using var loser = new NeuRailDbContext(options, new FixedWorkspaceContext(_workspaceId));
        Add(winner, kind, "racer");
        Add(loser, kind, "Racer");
        await winner.SaveChangesAsync(Ct);

        var problem = await UniqueNames.SaveAsync(() => loser.SaveChangesAsync(Ct), "In use.", "The row has problems.");

        Assert.NotNull(problem);
        Assert.Equal(["In use."], problem.ProblemDetails.Errors["name"]);
        Assert.Equal("The row has problems.", problem.ProblemDetails.Title);
    }

    [Fact]
    public async Task UniqueNamesSave_NoConflict_IsNull()
    {
        var saved = false;

        var problem = await UniqueNames.SaveAsync(() => Task.FromResult(saved = true), "In use.", "The row has problems.");

        Assert.Null(problem);
        Assert.True(saved);
    }

    private static void Add(NeuRailDbContext db, string kind, string name)
    {
        switch (kind)
        {
            case "variable":
                db.Variables.Add(new Variable { Id = Guid.NewGuid(), Name = name, Value = "x" });
                break;
            case "apiKey":
                db.ApiKeys.Add(new ApiKey { Id = Guid.NewGuid(), Name = name, ProtectedValue = "protected" });
                break;
            default:
                db.DocumentStores.Add(new DocumentStore { Id = Guid.NewGuid(), Name = name, Kind = StoreKind.Local, Root = "Documents" });
                break;
        }
    }

    private static async Task AssertCapAsync(HttpResponseMessage response, string message)
    {
        var errors = await ProjectApiTests.AssertProblemAsync(response, "name");
        Assert.Contains(message, errors.GetProperty("name")[0].GetString(), StringComparison.Ordinal);
    }

    private Task FillAsync<T>(int count, Func<int, T> row)
        where T : class =>
        _factory.ChangeInWorkspaceAsync(_workspaceId, db =>
        {
            db.Set<T>().AddRange(Enumerable.Range(0, count).Select(row));
            return Task.CompletedTask;
        });
}
