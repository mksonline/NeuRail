using System.Net;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Credentials;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Network;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using OllamaSharp.Models.Exceptions;

namespace NeuRail.Infrastructure.Tests.Credentials;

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
        { "401", "The model server refused the credential \"Fake\"." },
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
    public async Task GetAsync_EchoCredential_AnswersAndIsKeptForTheRequest()
    {
        await AddAsync("Echo", "echo");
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

        Assert.Equal("This workspace has no credential named \"Local Ollama\".", exception.Message);
    }

    [Fact]
    public async Task GetAsync_NoCredentialChosen_SaysToCreateOrPickOne()
    {
        await using var scope = _host.CreateScope();

        var exception = await Assert.ThrowsAsync<WidgetException>(
            () => scope.ServiceProvider.GetRequiredService<IChatClientProvider>().GetAsync(default, Token));

        Assert.Equal("This workspace has no credential named \"\".", exception.Message);
    }

    [Fact]
    public async Task GetAsync_CredentialOfAnotherWorkspace_IsNotFound()
    {
        var other = Guid.NewGuid();
        await using (var scope = _host.CreateScope())
        {
            var db = new NeuRailDbContext(
                scope.ServiceProvider.GetRequiredService<Microsoft.EntityFrameworkCore.DbContextOptions<NeuRailDbContext>>(),
                Workspaces.FixedWorkspaceContext.None);
            db.Workspaces.Add(new Workspace { Id = other, Name = "Other" });
            db.Credentials.Add(new Credential { Id = Guid.NewGuid(), WorkspaceId = other, Name = "Theirs", Kind = "echo" });
            await db.SaveChangesAsync(Token);
        }

        await using var mine = _host.CreateScope();

        await Assert.ThrowsAsync<WidgetException>(
            () => mine.ServiceProvider.GetRequiredService<IChatClientProvider>().GetAsync(new CredentialRef("Theirs"), Token));
    }

    [Fact]
    public async Task GetAsync_KindTheServerDoesntOffer_SaysToCreateItAgain()
    {
        await AddAsync("Old", "retired-kind");
        await using var scope = _host.CreateScope();

        var exception = await Assert.ThrowsAsync<WidgetException>(
            () => scope.ServiceProvider.GetRequiredService<IChatClientProvider>().GetAsync(new CredentialRef("Old"), Token));

        Assert.Contains("\"retired-kind\"", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetAsync_SecretsFromAnotherKeyRing_SaysToEnterThemAgain()
    {
        var foreign = new CredentialVault(new EphemeralDataProtectionProvider()).Protect("{\"token\":\"t\"}");
        await AddAsync("Fake", FakeKind.KindId, protectedSecrets: foreign);
        await using var scope = _host.CreateScope();

        var exception = await Assert.ThrowsAsync<WidgetException>(
            () => scope.ServiceProvider.GetRequiredService<IChatClientProvider>().GetAsync(new CredentialRef("Fake"), Token));

        Assert.Equal("The secrets of the credential \"Fake\" can't be read on this server.", exception.Message);
    }

    [Fact]
    public async Task GetAsync_SecretSavedForPlainHttpToAPublicHost_IsRefusedBeforeAnyCall()
    {
        await using (var setup = _host.CreateScope())
        {
            // Saved before the rule existed: a save would refuse it now.
            var secrets = setup.ServiceProvider.GetRequiredService<CredentialVault>().Protect("{\"apiKey\":\"sk-old\"}");
            await AddAsync("Old", "openai-compatible", "{\"baseUrl\":\"http://8.8.8.8/v1\"}", secrets);
        }

        await using var scope = _host.CreateScope();
        var exception = await Assert.ThrowsAsync<WidgetException>(
            () => scope.ServiceProvider.GetRequiredService<IChatClientProvider>().GetAsync(new CredentialRef("Old"), Token));

        Assert.StartsWith("The credential \"Old\" can't be used: Use an https address", exception.Message, StringComparison.Ordinal);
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
        await AddAsync("Fake", FakeKind.KindId);

        var exception = await Assert.ThrowsAsync<WidgetException>(() => ChatAsync("Fake", Token));

        Assert.Equal(message, exception.Message);
        Assert.False(string.IsNullOrWhiteSpace(exception.Recommendation));
    }

    [Fact]
    public async Task Chat_UnknownFailure_StaysUnexpected()
    {
        _fake.Failure = () => new InvalidOperationException("Bug in a provider.");
        await AddAsync("Fake", FakeKind.KindId);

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
        await AddAsync("Fake", FakeKind.KindId);

        await Assert.ThrowsAsync<OperationCanceledException>(() => ChatAsync("Fake", cancellation.Token));
    }

    [Theory]
    [InlineData(401, "The model server refused the credential \"Hosted\".")]
    [InlineData(404, "The model \"m1\" isn't available on the server of \"Hosted\".")]
    [InlineData(429, "The model server of \"Hosted\" is busy or out of quota.")]
    [InlineData(500, "The model server of \"Hosted\" answered with an error (500).")]
    public async Task Chat_OpenAICompatibleErrorStatus_IsTranslated(int status, string message)
    {
        await using var server = await FakeModelServer.StartAsync(app => app.MapPost(
            "/v1/chat/completions", () => FakeModelServer.Json(status, """{"error":{"message":"nope","type":"invalid_request_error"}}""")));
        await AddAsync("Hosted", "openai-compatible", $$"""{"baseUrl":"{{server.BaseUrl}}v1"}""");

        var exception = await Assert.ThrowsAsync<WidgetException>(() => ChatAsync("Hosted", Token));

        Assert.Equal(message, exception.Message);
    }

    private async Task<ChatResponse> ChatAsync(string credential, CancellationToken cancellationToken)
    {
        await using var scope = _host.CreateScope();
        var client = await scope.ServiceProvider.GetRequiredService<IChatClientProvider>().GetAsync(new CredentialRef(credential), Token);
        return await client.GetResponseAsync("Hello", new ChatOptions { ModelId = "m1" }, cancellationToken);
    }

    private async Task AddAsync(string name, string kind, string settings = "{}", string? protectedSecrets = null)
    {
        await using var scope = _host.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
        db.Credentials.Add(new Credential { Id = Guid.NewGuid(), Name = name, Kind = kind, Settings = settings, ProtectedSecrets = protectedSecrets });
        await db.SaveChangesAsync(Token);
    }
}
