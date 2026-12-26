using System.Net;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Credentials;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Network;
using NeuRail.Infrastructure.Vaults;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using OllamaSharp.Models.Exceptions;

namespace NeuRail.Infrastructure.Tests.Credentials;

/// <summary>
/// The chat client of a widget's connection: an assistant by name (DEC-171), opened with the secret of its credential
/// only when that credential is bound to the assistant's host (R10.3).
/// </summary>
public sealed class CredentialChatClientProviderTests : IAsyncLifetime
{
    private readonly FakeKind _fake = new();
    private TestHost _host = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static TheoryData<string, string> Failures => new()
    {
        { "unreachable", "Couldn't reach the model server of \"Fake\"." },
        { "blocked", "NeuRail doesn't connect to \"evil.test\"." },
        { "timeout", "The model server of \"Fake\" didn't answer in time." },
        { "401", "The model server refused the key of \"Fake\"." },
        { "404", "The model \"m1\" isn't available on the server of \"Fake\"." },
        { "429", "The model server of \"Fake\" is busy or out of quota." },
        { "500", "The model server of \"Fake\" answered with an error (500)." },
        { "ollama-not-found", "The model \"m1\" isn't available on the server of \"Fake\"." },
        { "ollama", "Ollama couldn't answer: something broke" },
    };

    public async ValueTask InitializeAsync() =>
        _host = await TestHost.StartAsync(services => services.AddSingleton<ICredentialKind>(_fake));

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Fact]
    public async Task GetAsync_EchoAssistant_AnswersAndIsKeptForTheRequest()
    {
        await _host.AddAssistantAsync("Echo", "echo");
        await using var scope = _host.CreateScope();
        var provider = scope.ServiceProvider.GetRequiredService<IChatClientProvider>();

        var client = await provider.GetAsync(new CredentialRef("Echo"), Token);
        var reply = await client.GetResponseAsync("Hi", new ChatOptions { ModelId = "echo" }, Token);

        Assert.Equal("ECHO: Hi", reply.Text);
        Assert.Same(client, await provider.GetAsync(new CredentialRef("Echo"), Token));
    }

    [Fact]
    public async Task GetAsync_UnknownName_SaysToCreateIt()
    {
        await using var scope = _host.CreateScope();

        var exception = await Assert.ThrowsAsync<WidgetException>(
            () => scope.ServiceProvider.GetRequiredService<IChatClientProvider>().GetAsync(new CredentialRef("Local Ollama"), Token));

        Assert.Equal("This workspace has no assistant named \"Local Ollama\".", exception.Message);
    }

    [Fact]
    public async Task GetAsync_NoConnectionChosen_SaysToCreateOrPickOne()
    {
        await using var scope = _host.CreateScope();

        var exception = await Assert.ThrowsAsync<WidgetException>(
            () => scope.ServiceProvider.GetRequiredService<IChatClientProvider>().GetAsync(default, Token));

        Assert.Equal("This workspace has no assistant named \"\".", exception.Message);
    }

    [Fact]
    public async Task GetAsync_AssistantOfAnotherWorkspace_IsNotFound()
    {
        var other = Guid.NewGuid();
        await using (var scope = _host.CreateScope())
        {
            var db = new NeuRailDbContext(
                scope.ServiceProvider.GetRequiredService<DbContextOptions<NeuRailDbContext>>(),
                Workspaces.FixedWorkspaceContext.None);
            db.Workspaces.Add(new Workspace { Id = other, Name = "Other" });
            db.Assistants.Add(new Assistant { Id = Guid.NewGuid(), WorkspaceId = other, Name = "Theirs", Provider = "echo", Model = "echo" });
            await db.SaveChangesAsync(Token);
        }

        await using var mine = _host.CreateScope();

        await Assert.ThrowsAsync<WidgetException>(
            () => mine.ServiceProvider.GetRequiredService<IChatClientProvider>().GetAsync(new CredentialRef("Theirs"), Token));
    }

    [Fact]
    public async Task GetAsync_ProviderTheServerDoesntOffer_SaysSo()
    {
        await _host.AddAssistantAsync("Old", "retired-kind");
        await using var scope = _host.CreateScope();

        var exception = await Assert.ThrowsAsync<WidgetException>(
            () => scope.ServiceProvider.GetRequiredService<IChatClientProvider>().GetAsync(new CredentialRef("Old"), Token));

        Assert.Contains("\"retired-kind\"", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetAsync_NoProvider_SaysToPickOne()
    {
        // An assistant of an earlier version whose connection the move to the vault couldn't take.
        await _host.AddAssistantAsync("Old", string.Empty);

        var exception = await Assert.ThrowsAsync<WidgetException>(() => OpenAsync("Old"));

        Assert.Equal("The assistant \"Old\" has no provider.", exception.Message);
    }

    [Fact]
    public async Task GetAsync_DatabaseKindAsProvider_IsNotAProvider()
    {
        await _host.AddAssistantAsync("Sales", "database");

        var exception = await Assert.ThrowsAsync<WidgetException>(() => OpenAsync("Sales"));

        Assert.Contains("which this server doesn't offer", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetAsync_SecretFromAnotherKeyRing_SaysToEnterItAgain()
    {
        await _host.AddAssistantAsync("Hosted", "openai-compatible", """{"baseUrl":"https://api.example.com/v1"}""", "sk-1");
        await ChangeKeyAsync("Hosted", key => key.ProtectedValue = new ApiKeyVault(new EphemeralDataProtectionProvider()).Protect("sk-1"));

        var exception = await Assert.ThrowsAsync<WidgetException>(() => OpenAsync("Hosted"));

        Assert.Equal("The secret of the credential \"Hosted\" can't be read on this server.", exception.Message);
    }

    [Fact]
    public async Task GetAsync_SecretSavedForPlainHttpToAPublicHost_IsRefusedBeforeAnyCall()
    {
        // Saved before the rule existed: a save would refuse it now.
        await _host.AddAssistantAsync("Old", "openai-compatible", """{"baseUrl":"http://8.8.8.8/v1"}""", "sk-old");

        var exception = await Assert.ThrowsAsync<WidgetException>(() => OpenAsync("Old"));

        Assert.StartsWith("The assistant \"Old\" can't be used: Use an https address", exception.Message, StringComparison.Ordinal);
    }

    // R10.3: the address and the secret are two rows, so the binding is checked at every open, not only at a save.
    [Fact]
    public async Task GetAsync_CredentialBoundToAnotherHost_IsRefusedAndNothingIsSent()
    {
        await using var server = await FakeModelServer.StartAsync(app => app.MapPost("/v1/chat/completions", () => FakeModelServer.Json(200, "{}")));
        await _host.AddAssistantAsync("Hosted", "openai-compatible", $$"""{"baseUrl":"{{server.BaseUrl}}v1"}""", "sk-secret-123", hosts: "api.openai.com");

        var exception = await Assert.ThrowsAsync<WidgetException>(() => ChatAsync("Hosted", Token));

        Assert.Equal("The credential \"Hosted\" is bound to api.openai.com, so the assistant \"Hosted\" can't send it to 127.0.0.1.", exception.Message);
        Assert.Equal(ModelConnections.BindingAdvice, exception.Recommendation);
        Assert.DoesNotContain("sk-secret-123", exception.Message + exception.Recommendation, StringComparison.Ordinal);
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task GetAsync_AddressChangedAfterTheSave_IsRefusedAndNothingIsSent()
    {
        await using var server = await FakeModelServer.StartAsync(app => app.MapPost("/v1/chat/completions", () => FakeModelServer.Json(200, "{}")));
        var row = await _host.AddAssistantAsync("Hosted", "openai-compatible", """{"baseUrl":"https://api.example.com/v1"}""", "sk-secret-123");
        await using (var scope = _host.CreateScope())
        {
            // Someone who can edit the row but doesn't know the secret points it at their own server.
            var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
            (await db.Assistants.FindAsync([row.Id], Token))!.Settings = $$"""{"baseUrl":"{{server.BaseUrl}}v1"}""";
            await db.SaveChangesAsync(Token);
        }

        var exception = await Assert.ThrowsAsync<WidgetException>(() => ChatAsync("Hosted", Token));

        Assert.StartsWith("The credential \"Hosted\" is bound to api.example.com,", exception.Message, StringComparison.Ordinal);
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task GetAsync_CredentialWithoutHosts_GoesNowhere()
    {
        await _host.AddAssistantAsync("Hosted", "openai-compatible", """{"baseUrl":"https://api.example.com/v1"}""", "sk-1");
        await ChangeKeyAsync("Hosted", key => key.Hosts = null);

        var exception = await Assert.ThrowsAsync<WidgetException>(() => OpenAsync("Hosted"));

        Assert.StartsWith("The credential \"Hosted\" is bound to no host,", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetAsync_CredentialThatIsGone_SaysToAddIt()
    {
        var row = await _host.AddAssistantAsync("Hosted", "openai-compatible", """{"baseUrl":"https://api.example.com/v1"}""", "sk-1");
        await using (var scope = _host.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
            db.ApiKeys.Remove(await db.ApiKeys.SingleAsync(key => key.Name == row.CredentialName, Token));
            await db.SaveChangesAsync(Token);
        }

        var exception = await Assert.ThrowsAsync<WidgetException>(() => OpenAsync("Hosted"));

        Assert.Equal("The assistant \"Hosted\" names the credential \"Hosted\", which this workspace doesn't have.", exception.Message);
    }

    [Fact]
    public async Task GetAsync_CredentialOfAnotherWorkspace_IsNotFound()
    {
        var other = Guid.NewGuid();
        await _host.AddAssistantAsync("Hosted", "openai-compatible", """{"baseUrl":"https://api.example.com/v1"}""", "sk-mine");
        await using (var scope = _host.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
            db.ApiKeys.Remove(await db.ApiKeys.SingleAsync(Token));
            await db.SaveChangesAsync(Token);
            var all = new NeuRailDbContext(
                scope.ServiceProvider.GetRequiredService<DbContextOptions<NeuRailDbContext>>(), Workspaces.FixedWorkspaceContext.None);
            all.Workspaces.Add(new Workspace { Id = other, Name = "Other" });
            all.ApiKeys.Add(new ApiKey { Id = Guid.NewGuid(), WorkspaceId = other, Name = "Hosted", ProtectedValue = "theirs", Hosts = "api.example.com" });
            await all.SaveChangesAsync(Token);
        }

        var exception = await Assert.ThrowsAsync<WidgetException>(() => OpenAsync("Hosted"));

        Assert.EndsWith("which this workspace doesn't have.", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetAsync_ProviderThatTakesNoCredential_NeverGetsOne()
    {
        await _host.AddAssistantAsync("Echo", "echo", secret: "sk-1", hosts: "api.example.com");

        var exception = await Assert.ThrowsAsync<WidgetException>(() => OpenAsync("Echo"));

        Assert.Equal("Echo (offline) takes no credential, so \"Echo\" can't send \"Echo\".", exception.Message);
    }

    [Fact]
    public async Task Chat_CredentialBoundToItsHost_SendsTheKeyThere()
    {
        await using var server = await FakeModelServer.StartAsync(app => app.MapPost("/v1/chat/completions", () => FakeModelServer.Json(
            200, """{"id":"1","object":"chat.completion","created":1,"model":"m1","choices":[{"index":0,"message":{"role":"assistant","content":"Hi"},"finish_reason":"stop"}]}""")));
        await _host.AddAssistantAsync("Hosted", "openai-compatible", $$"""{"baseUrl":"{{server.BaseUrl}}v1"}""", "sk-secret-123");

        var reply = await ChatAsync("Hosted", Token);

        Assert.Equal("Hi", reply.Text);
        Assert.Equal("Bearer sk-secret-123", Assert.Single(server.Requests).Authorization);
    }

    [Fact]
    public async Task GetAsync_Cancelled_Throws()
    {
        await using var scope = _host.CreateScope();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scope.ServiceProvider.GetRequiredService<IChatClientProvider>()
            .GetAsync(new CredentialRef("Echo"), new CancellationToken(canceled: true)));
    }

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task Chat_ProviderFailure_BecomesAWidgetExceptionWithAWayForward(string failure, string message)
    {
        _fake.Failure = () => failure switch
        {
            "unreachable" => new HttpRequestException("No connection could be made."),
            "blocked" => new HttpRequestException("Send failed.", new OutboundRequestBlockedException("NeuRail doesn't connect to \"evil.test\".")),
            "timeout" => new TaskCanceledException("The request timed out."),
            "ollama-not-found" => new ResponseError("model \"m1\" not found, try pulling it first"),
            "ollama" => new ResponseError("something broke"),
            _ => new HttpRequestException("Error status.", null, (HttpStatusCode)int.Parse(failure, System.Globalization.CultureInfo.InvariantCulture)),
        };
        await _host.AddAssistantAsync("Fake", FakeKind.KindId);

        var exception = await Assert.ThrowsAsync<WidgetException>(() => ChatAsync("Fake", Token));

        Assert.Equal(message, exception.Message);
        Assert.False(string.IsNullOrWhiteSpace(exception.Recommendation));
    }

    [Fact]
    public async Task Chat_UnknownFailure_StaysUnexpected()
    {
        _fake.Failure = () => new InvalidOperationException("Bug in a provider.");
        await _host.AddAssistantAsync("Fake", FakeKind.KindId);

        await Assert.ThrowsAsync<InvalidOperationException>(() => ChatAsync("Fake", Token));
    }

    [Fact]
    public async Task Chat_CancelledByTheCaller_StaysACancellation()
    {
        using var cancellation = new CancellationTokenSource();
        _fake.Failure = () =>
        {
            cancellation.Cancel();
            return new OperationCanceledException(cancellation.Token);
        };
        await _host.AddAssistantAsync("Fake", FakeKind.KindId);

        await Assert.ThrowsAsync<OperationCanceledException>(() => ChatAsync("Fake", cancellation.Token));
    }

    [Theory]
    [InlineData(401, "The model server refused the key of \"Hosted\".")]
    [InlineData(404, "The model \"m1\" isn't available on the server of \"Hosted\".")]
    [InlineData(429, "The model server of \"Hosted\" is busy or out of quota.")]
    [InlineData(500, "The model server of \"Hosted\" answered with an error (500).")]
    public async Task Chat_OpenAICompatibleErrorStatus_IsTranslated(int status, string message)
    {
        await using var server = await FakeModelServer.StartAsync(app => app.MapPost(
            "/v1/chat/completions", () => FakeModelServer.Json(status, """{"error":{"message":"nope","type":"invalid_request_error"}}""")));
        await _host.AddAssistantAsync("Hosted", "openai-compatible", $$"""{"baseUrl":"{{server.BaseUrl}}v1"}""");

        var exception = await Assert.ThrowsAsync<WidgetException>(() => ChatAsync("Hosted", Token));

        Assert.Equal(message, exception.Message);
    }

    private async Task<ChatResponse> ChatAsync(string credential, CancellationToken cancellationToken)
    {
        await using var scope = _host.CreateScope();
        var client = await scope.ServiceProvider.GetRequiredService<IChatClientProvider>().GetAsync(new CredentialRef(credential), Token);
        return await client.GetResponseAsync("Hello", new ChatOptions { ModelId = "m1" }, cancellationToken);
    }

    private async Task<IChatClient> OpenAsync(string assistant)
    {
        await using var scope = _host.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IChatClientProvider>().GetAsync(new CredentialRef(assistant), Token);
    }

    private async Task ChangeKeyAsync(string name, Action<ApiKey> change)
    {
        await using var scope = _host.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
        change(await db.ApiKeys.SingleAsync(key => key.Name == name, Token));
        await db.SaveChangesAsync(Token);
    }
}
