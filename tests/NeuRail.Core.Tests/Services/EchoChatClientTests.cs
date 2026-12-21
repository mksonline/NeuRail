using NeuRail.Core.Services;
using Microsoft.Extensions.AI;

namespace NeuRail.Core.Tests.Services;

public sealed class EchoChatClientTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task GetResponseAsync_Conversation_EchoesTheLastUserMessage()
    {
        using var client = new EchoChatClient();
        ChatMessage[] messages =
        [
            new(ChatRole.System, "Be brief."),
            new(ChatRole.User, "first"),
            new(ChatRole.Assistant, "ok"),
            new(ChatRole.User, "Write a cheerful one-line hello to World."),
        ];

        var response = await client.GetResponseAsync(messages, cancellationToken: Token);

        Assert.Equal("ECHO: Write a cheerful one-line hello to World.", response.Text);
        Assert.Equal(EchoChatClient.ModelId, response.ModelId);
    }

    [Fact]
    public async Task GetResponseAsync_AnyMessages_ReportsTokensAtFourCharactersEach()
    {
        using var client = new EchoChatClient();

        // DEC-091: "Be brief." (9) + "hello" (5) = 14 characters in, 4 tokens; "ECHO: hello" (11) out, 3 tokens.
        var response = await client.GetResponseAsync([new(ChatRole.System, "Be brief."), new(ChatRole.User, "hello")], cancellationToken: Token);

        Assert.Equal((4L, 3L, 7L), (response.Usage!.InputTokenCount, response.Usage.OutputTokenCount, response.Usage.TotalTokenCount));
    }

    [Fact]
    public async Task GetStreamingResponseAsync_AnyMessages_EndsWithTheUsage()
    {
        using var client = new EchoChatClient();

        var updates = await client.GetStreamingResponseAsync([new(ChatRole.User, "hello")], cancellationToken: Token).ToListAsync(Token);

        var usage = Assert.Single(updates.SelectMany(update => update.Contents).OfType<UsageContent>());
        Assert.Equal((2L, 3L), (usage.Details.InputTokenCount, usage.Details.OutputTokenCount));
        Assert.Equal("ECHO: hello", updates.ToChatResponse().Text);
    }

    [Fact]
    public async Task GetResponseAsync_JsonMode_AnswersAnEmptyObject()
    {
        using var client = new EchoChatClient();

        var plain = await client.GetResponseAsync([new ChatMessage(ChatRole.User, "x")], new ChatOptions { ResponseFormat = ChatResponseFormat.Json }, Token);
        var schema = await client.GetResponseAsync([new ChatMessage(ChatRole.User, "x")], new ChatOptions { ResponseFormat = ChatResponseFormat.ForJsonSchema(System.Text.Json.JsonDocument.Parse("{}").RootElement) }, Token);
        var text = await client.GetResponseAsync([new ChatMessage(ChatRole.User, "x")], new ChatOptions { ResponseFormat = ChatResponseFormat.Text }, Token);

        Assert.Equal((EchoChatClient.JsonReply, EchoChatClient.JsonReply, "ECHO: x"), (plain.Text, schema.Text, text.Text));
    }

    [Fact]
    public async Task GetResponseAsync_ModelInOptions_IsReported()
    {
        using var client = new EchoChatClient();

        var response = await client.GetResponseAsync([new(ChatRole.User, "hi")], new ChatOptions { ModelId = "llama3.2" }, Token);

        Assert.Equal("llama3.2", response.ModelId);
    }

    [Fact]
    public async Task GetResponseAsync_NoUserMessage_EchoesNothing()
    {
        using var client = new EchoChatClient();

        var response = await client.GetResponseAsync([new(ChatRole.System, "Be brief.")], cancellationToken: Token);

        Assert.Equal(EchoChatClient.Prefix, response.Text);
    }

    [Fact]
    public async Task GetResponseAsync_Cancelled_Throws()
    {
        using var client = new EchoChatClient();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.GetResponseAsync([new(ChatRole.User, "hi")], cancellationToken: new CancellationToken(canceled: true)));
    }

    [Fact]
    public async Task GetResponseAsync_NullMessages_Throws()
    {
        using var client = new EchoChatClient();

        await Assert.ThrowsAsync<ArgumentNullException>(() => client.GetResponseAsync(null!, cancellationToken: Token));
    }

    [Fact]
    public async Task GetStreamingResponseAsync_Prompt_YieldsTheWholeReplyOnce()
    {
        using var client = new EchoChatClient();
        var updates = new List<ChatResponseUpdate>();

        await foreach (var update in client.GetStreamingResponseAsync([new(ChatRole.User, "hi")], cancellationToken: Token))
        {
            updates.Add(update);
        }

        var only = Assert.Single(updates);
        Assert.Equal("ECHO: hi", only.Text);
        Assert.Equal(ChatRole.Assistant, only.Role);
    }

    [Fact]
    public void GetService_KnownAndUnknownTypes_ReturnsWhatItHas()
    {
        using var client = new EchoChatClient();

        var metadata = Assert.IsType<ChatClientMetadata>(client.GetService(typeof(ChatClientMetadata)));
        Assert.Equal("echo", metadata.ProviderName);
        Assert.Equal(EchoChatClient.ModelId, metadata.DefaultModelId);
        Assert.Same(client, client.GetService(typeof(IChatClient)));
        Assert.Null(client.GetService(typeof(string)));
        Assert.Null(client.GetService(typeof(IChatClient), serviceKey: "other"));
        Assert.Throws<ArgumentNullException>(() => client.GetService(null!));
    }
}
