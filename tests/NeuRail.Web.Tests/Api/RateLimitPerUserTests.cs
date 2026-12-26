using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using NeuRail.Core.Model;
using NeuRail.Core.Serialization;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.TestKit;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Web.Tests.Api;

/// <summary>
/// Rate limits per user (R4.7): a signed-in user's requests are counted under the user, not the address; Check has its
/// own budget; the run-control commands and the export are limited too. And the export's check-first answer (R4.13).
/// </summary>
public sealed class RateLimitPerUserTests
{
    private const string Password = "correct horse battery";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static WorkflowDocument HelloWorld { get; } = ProjectSerializer.Read(Fixtures.Read(Fixtures.HelloWorld)).Project!.Workflows[0];

    [Fact]
    public async Task Check_TwoUsersBehindOneAddress_EachHaveTheirOwnBudget()
    {
        await using var factory = new NeuRailAppFactory { EditingRequestsPerMinute = 2 };
        var ada = await factory.SignedInClientAsync("ada@neurail.test");
        var grace = await factory.SignedInClientAsync("grace@neurail.test");
        var adasProject = await NeuRailAppFactory.CreateSampleProjectAsync(ada, "Ada's");
        var gracesProject = await NeuRailAppFactory.CreateSampleProjectAsync(grace, "Grace's");

        var adas = new List<HttpStatusCode>();
        for (var attempt = 0; attempt < 3; attempt++)
        {
            adas.Add(await CheckAsync(ada, adasProject));
        }

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests], adas);
        Assert.Equal(HttpStatusCode.OK, await CheckAsync(grace, gracesProject));
    }

    [Fact]
    public async Task Check_OneUserFromTwoBrowsers_SharesOneBudget()
    {
        // A new session, or a new address, doesn't buy a new budget.
        await using var factory = new NeuRailAppFactory { EditingRequestsPerMinute = 2 };
        var first = await factory.SignedInClientAsync("ada@neurail.test");
        var second = await factory.SignInAsync("ada@neurail.test", Password);
        var project = await NeuRailAppFactory.CreateSampleProjectAsync(first, "Hello World");

        Assert.Equal(HttpStatusCode.OK, await CheckAsync(first, project));
        Assert.Equal(HttpStatusCode.OK, await CheckAsync(second, project));
        Assert.Equal(HttpStatusCode.TooManyRequests, await CheckAsync(first, project));
        Assert.Equal(HttpStatusCode.TooManyRequests, await CheckAsync(second, project));
    }

    [Fact]
    public async Task Check_AsTheUserEdits_DoesNotUseUpTheRunsBudget()
    {
        await using var factory = new NeuRailAppFactory { SensitiveRequestsPerMinute = 4, EditingRequestsPerMinute = 10 };
        var client = await factory.SignedInClientAsync("ada@neurail.test");
        var project = await NeuRailAppFactory.CreateSampleProjectAsync(client, "Hello World");

        for (var attempt = 0; attempt < 5; attempt++)
        {
            Assert.Equal(HttpStatusCode.OK, await CheckAsync(client, project));
        }

        var runs = new List<HttpStatusCode>();
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var response = await client.PostAsJsonAsync($"api/v1/projects/{project}/workflows/main/runs", new RunRequestDto(HelloWorld), Ct);
            await response.Content.ReadAsStringAsync(Ct);
            runs.Add(response.StatusCode);
        }

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests], runs);
    }

    [Theory]
    [InlineData("pause")]
    [InlineData("step")]
    [InlineData("step-into")]
    [InlineData("continue")]
    [InlineData("stop")]
    public async Task RunControl_TooManyRequests_Is429(string command)
    {
        await using var factory = new NeuRailAppFactory { EditingRequestsPerMinute = 2 };
        var client = await factory.SignedInClientAsync("ada@neurail.test");

        var statuses = new List<HttpStatusCode>();
        for (var attempt = 0; attempt < 3; attempt++)
        {
            statuses.Add((await client.PostAsync($"api/v1/runs/no-such-run/{command}", null, Ct)).StatusCode);
        }

        Assert.Equal([HttpStatusCode.NotFound, HttpStatusCode.NotFound, HttpStatusCode.TooManyRequests], statuses);
    }

    [Fact]
    public async Task RunControl_ContinueWithEdits_SharesTheRunControlBudget()
    {
        await using var factory = new NeuRailAppFactory { EditingRequestsPerMinute = 1 };
        var client = await factory.SignedInClientAsync("ada@neurail.test");

        var first = await client.PostAsync("api/v1/runs/no-such-run/stop", null, Ct);
        var second = await client.PostAsJsonAsync("api/v1/runs/no-such-run/continue-with-edits", new ContinueEditsDto([]), Ct);

        Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.TooManyRequests), (first.StatusCode, second.StatusCode));
    }

    [Fact]
    public async Task Export_TooManyRequests_Is429AndTheCheckCountsToo()
    {
        await using var factory = new NeuRailAppFactory { SensitiveRequestsPerMinute = 3 };
        var client = await factory.SignedInClientAsync("ada@neurail.test");
        var project = await NeuRailAppFactory.CreateSampleProjectAsync(client, "Hello World");

        var statuses = new List<HttpStatusCode>
        {
            (await client.GetAsync($"api/v1/projects/{project}/export?check=true", Ct)).StatusCode,
            (await client.GetAsync($"api/v1/projects/{project}/export", Ct)).StatusCode,
            (await client.GetAsync($"api/v1/projects/{project}/export?check=true", Ct)).StatusCode,
            (await client.GetAsync($"api/v1/projects/{project}/export", Ct)).StatusCode,
        };

        Assert.Equal([HttpStatusCode.NoContent, HttpStatusCode.OK, HttpStatusCode.NoContent, HttpStatusCode.TooManyRequests], statuses);
    }

    [Fact]
    public async Task ExportCheck_Allowed_Is204WithNoFileAndNoAuditRow()
    {
        await using var factory = new NeuRailAppFactory();
        var client = await factory.SignedInClientAsync("ada@neurail.test");
        var project = await NeuRailAppFactory.CreateSampleProjectAsync(client, "Hello World");

        var response = await client.GetAsync($"api/v1/projects/{project}/export?check=true", Ct);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync(Ct));
        Assert.Equal(0, await AuditCountAsync(factory, AuditEventTypes.ProjectExported));
    }

    [Fact]
    public async Task ExportCheck_KeyTypedIntoAProperty_IsRefusedAndAuditedWithoutTheValue()
    {
        const string key = "sk-abcdefghijklmnop1234";
        await using var factory = new NeuRailAppFactory { ImportBytes = 64 * 1024 };
        var client = await factory.SignedInClientAsync("ada@neurail.test");
        var file = Fixtures.Read(Fixtures.HelloWorld).Replace("\"value\": \"World\"", $"\"value\": \"{key}\"", StringComparison.Ordinal);
        var imported = await client.PostAsJsonAsync("api/v1/projects/import", new ImportDto(file, true), Ct);
        var project = (await imported.Content.ReadFromJsonAsync<ImportResultDto>(System.Text.Json.JsonSerializerOptions.Web, Ct))!.Project!.Id;

        var response = await client.GetAsync($"api/v1/projects/{project}/export?check=true", Ct);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.DoesNotContain(key, body, StringComparison.Ordinal);
        Assert.Contains("holds what looks like a secret", body, StringComparison.Ordinal);
        Assert.Equal(1, await AuditCountAsync(factory, AuditEventTypes.ProjectExportRefused));
        await using var scope = factory.Services.CreateAsyncScope();
        var row = await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().AuditEvents.IgnoreQueryFilters().SingleAsync(item => item.Type == AuditEventTypes.ProjectExportRefused, Ct);
        Assert.Contains(project.ToString(), row.Details, StringComparison.Ordinal);
        Assert.DoesNotContain(key, row.Details, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExportCheck_SignedOutOrAnotherWorkspace_Is401Or404()
    {
        await using var factory = new NeuRailAppFactory();
        var ada = await factory.SignedInClientAsync("ada@neurail.test");
        var eve = await factory.SignedInClientAsync("eve@neurail.test");
        var project = await NeuRailAppFactory.CreateSampleProjectAsync(ada, "Hello World");

        var anonymous = await factory.CreateClient().GetAsync($"api/v1/projects/{project}/export?check=true", Ct);
        var other = await eve.GetAsync($"api/v1/projects/{project}/export?check=true", Ct);

        Assert.Equal((HttpStatusCode.Unauthorized, HttpStatusCode.NotFound), (anonymous.StatusCode, other.StatusCode));
    }

    [Fact]
    public void PartitionKey_SignedIn_IsTheUserWhateverTheAddress()
    {
        var context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "user-1")], "test")),
        };
        context.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.9");
        var elsewhere = new DefaultHttpContext { User = context.User };
        elsewhere.Connection.RemoteIpAddress = IPAddress.Parse("198.51.100.4");

        Assert.Equal("user:user-1", RateLimits.PartitionKey(context));
        Assert.Equal(RateLimits.PartitionKey(context), RateLimits.PartitionKey(elsewhere));
    }

    [Fact]
    public void PartitionKey_Anonymous_IsTheAddressAndNeverLooksLikeAUser()
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.9");
        var unsigned = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "user-1")])) };

        Assert.Equal("address:203.0.113.9", RateLimits.PartitionKey(context));
        Assert.Equal("address:unknown", RateLimits.PartitionKey(unsigned));
    }

    [Theory]
    [InlineData(RateLimits.SignIn)]
    [InlineData(RateLimits.Setup)]
    public void PartitionKey_SignInAndSetup_CountPerAddressEvenWithASession(string policy)
    {
        // An account holder gets no second budget on the anonymous pages (security review, M15).
        var context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "user-1")], "test")),
        };
        context.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.9");

        Assert.Equal("address:203.0.113.9", RateLimits.PartitionKey(context, policy));
        Assert.Equal("user:user-1", RateLimits.PartitionKey(context, RateLimits.Runs));
    }

    [Fact]
    public async Task Saves_TooManyRequests_Are429()
    {
        // Each save writes an audit row that is never pruned, so saves are counted (security review, M15).
        await using var factory = new NeuRailAppFactory { EditingRequestsPerMinute = 3 };
        var client = await factory.SignedInClientAsync("ada@neurail.test");
        var project = await NeuRailAppFactory.CreateProjectAsync(client, "Hello World");

        var statuses = new List<HttpStatusCode>
        {
            (await client.PutAsJsonAsync($"api/v1/projects/{project}", new { name = "Renamed" }, Ct)).StatusCode,
            (await client.PutAsJsonAsync($"api/v1/projects/{project}/workflows/main", new WorkflowSaveDto(1, HelloWorld), Ct)).StatusCode,
            (await client.PutAsJsonAsync($"api/v1/projects/{project}", new { name = "Again" }, Ct)).StatusCode,
            (await client.PutAsJsonAsync($"api/v1/projects/{project}", new { name = "Once more" }, Ct)).StatusCode,
        };

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests], statuses);
    }

    [Fact]
    public async Task NewAndDuplicatedProjects_TooManyRequests_Are429()
    {
        // Each writes a project.created row that is never pruned, so they count like imports (security review, Iteration 4 close).
        await using var factory = new NeuRailAppFactory { SensitiveRequestsPerMinute = 3 };
        var client = await factory.SignedInClientAsync("ada@neurail.test");
        var project = await NeuRailAppFactory.CreateProjectAsync(client, "Hello World");

        var statuses = new List<HttpStatusCode>
        {
            (await client.PostAsync($"api/v1/projects/{project}/duplicate", null, Ct)).StatusCode,
            (await client.PostAsJsonAsync("api/v1/projects", new { name = "Second" }, Ct)).StatusCode,
            (await client.PostAsync($"api/v1/projects/{project}/duplicate", null, Ct)).StatusCode,
            (await client.PostAsJsonAsync("api/v1/projects", new { name = "Third" }, Ct)).StatusCode,
        };

        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Created, HttpStatusCode.TooManyRequests, HttpStatusCode.TooManyRequests], statuses);
        Assert.Equal(3, await AuditCountAsync(factory, AuditEventTypes.ProjectCreated));
    }

    [Fact]
    public void PermitsPerMinute_CheckRunControlAndSaves_UseTheEditingLimitAndTheRestTheSensitiveOne()
    {
        var limits = new NeuRailLimits { SensitiveRequestsPerMinute = 20, EditingRequestsPerMinute = 120 };

        // The run log's reads (DEC-155) joined the editing group in M30: a page that reconnects asks as often as it edits.
        Assert.All((string[])[RateLimits.Check, RateLimits.RunControl, RateLimits.RunLog, RateLimits.Save], policy => Assert.Equal(120, RateLimits.PermitsPerMinute(policy, limits)));
        Assert.All(RateLimits.All.Except([RateLimits.Check, RateLimits.RunControl, RateLimits.RunLog, RateLimits.Save]), policy => Assert.Equal(20, RateLimits.PermitsPerMinute(policy, limits)));
        Assert.Equal(1, RateLimits.PermitsPerMinute(RateLimits.Check, new NeuRailLimits { EditingRequestsPerMinute = 0 }));
    }

    private static async Task<HttpStatusCode> CheckAsync(HttpClient client, Guid project) =>
        (await client.PostAsJsonAsync($"api/v1/projects/{project}/workflows/main/check", new CheckRequestDto(HelloWorld), Ct)).StatusCode;

    private static async Task<int> AuditCountAsync(NeuRailAppFactory factory, string type)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().AuditEvents.IgnoreQueryFilters().CountAsync(row => row.Type == type, Ct);
    }
}
