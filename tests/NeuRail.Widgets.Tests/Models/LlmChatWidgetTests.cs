using NeuRail.Core.Descriptors;
using NeuRail.Core.Model;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.TestKit;
using NeuRail.Widgets.Models;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Tests.Models;

public sealed class LlmChatWidgetTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Execute_EchoCredential_RepliesWithTheEcho()
    {
        var harness = Echo().WithInput(w => w.Prompt, "Hello");

        await harness.RunAsync(Token);

        Assert.Equal("ECHO: Hello", harness.Output(w => w.Response));
        Assert.Equal(new CredentialRef("Echo"), Assert.Single(harness.ChatClients.Requests));
    }

    [Fact]
    public async Task Execute_EverySettingOfTheAgent_IsSentToTheModel()
    {
        var client = new RecordingChatClient();
        var harness = new WidgetTestHarness<LlmChatWidget>(
            w => w.Agent = new AgentRef("Brief"),
            services => services.AddSingleton<IChatClientProvider>(new FakeChatClientProvider(_ => client)))
            .WithAgent(new AgentDefinition { Name = "Brief", Assistant = "Local Ollama", Model = "llama3.2", Instructions = "Be brief.", Temperature = 0.2, MaxOutputTokens = 50 })
            .WithInput(w => w.Prompt, "Hello");

        await harness.RunAsync(Token);

        Assert.Equal("OK", harness.Output(w => w.Response));
        Assert.Collection(
            client.Messages,
            message => Assert.Equal((ChatRole.System, "Be brief."), (message.Role, message.Text)),
            message => Assert.Equal((ChatRole.User, "Hello"), (message.Role, message.Text)));
        Assert.Equal("llama3.2", client.Options!.ModelId);
        Assert.Equal(0.2f, client.Options.Temperature);
        Assert.Equal(50, client.Options.MaxOutputTokens);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public async Task Execute_NoInstructions_SendsOnlyThePromptWithTheProvidersDefaults(string? instructions)
    {
        var client = new RecordingChatClient();
        var harness = new WidgetTestHarness<LlmChatWidget>(
            Configure,
            services => services.AddSingleton<IChatClientProvider>(new FakeChatClientProvider(_ => client)))
            .WithAgent(TestAgents.On("Echo", "echo") with { Instructions = instructions })
            .WithInput(w => w.Prompt, "Hello");

        await harness.RunAsync(Token);

        Assert.Equal(ChatRole.User, Assert.Single(client.Messages).Role);
        Assert.Null(client.Options!.Temperature);
        Assert.Null(client.Options.MaxOutputTokens);
    }

    [Fact]
    public async Task Execute_ProviderRefusesTheCredential_FailsWithItsMessage()
    {
        var harness = new WidgetTestHarness<LlmChatWidget>(
            Configure,
            services => services.AddSingleton<IChatClientProvider>(new FakeChatClientProvider(
                credential => throw new WidgetException($"No credential is named \"{credential.Name}\".", "Create it under Credentials."))))
            .WithAgent(TestAgents.On("Echo", "echo"))
            .WithInput(w => w.Prompt, "Hello");

        var exception = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Equal("No credential is named \"Echo\".", exception.Message);
        Assert.Equal("Create it under Credentials.", exception.Recommendation);
    }

    [Fact]
    public async Task Execute_NoPromptLinked_FailsAsAMissingInput()
    {
        var exception = await Assert.ThrowsAsync<WidgetException>(() => Echo().RunAsync(Token));

        Assert.Equal("The input \"Prompt\" has no value.", exception.Message);
    }

    [Fact]
    public async Task Execute_NoAgent_FailsAsRequired()
    {
        var harness = new WidgetTestHarness<LlmChatWidget>().WithInput(w => w.Prompt, "Hello");

        var exception = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Equal("\"Agent\" is required.", exception.Message);
    }

    [Fact]
    public async Task Execute_AgentTheProjectLacks_SaysSoAndAsksNoModel()
    {
        var harness = new WidgetTestHarness<LlmChatWidget>(Configure).WithInput(w => w.Prompt, "Hello");

        var exception = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Equal(("The project has no agent named \"Agent\".", "Pick another agent in the widget, or make this one again."), (exception.Message, exception.Recommendation));
        Assert.Empty(harness.ChatClients.Requests);
    }

    [Fact]
    public async Task Execute_Cancelled_Throws()
    {
        var harness = Echo().WithInput(w => w.Prompt, "Hello");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => harness.RunAsync(new CancellationToken(canceled: true)));
    }

    [Fact]
    public void Widget_WithItsAgent_RoundTripsThroughJson() => WidgetAssert.RoundTrips<LlmChatWidget>(w => w.Agent = new AgentRef("Reviewer"));

    [Fact]
    public void Descriptor_Always_NamesAnAgentAndHoldsNoModelSettings()
    {
        var descriptor = WidgetDescriptor.Create<LlmChatWidget>();

        Assert.Equal(("flowchemy.llm-chat", "LLM Chat", "Think", "SmartToy", 2), (descriptor.TypeId, descriptor.Name, descriptor.Category, descriptor.Icon, descriptor.Version));
        Assert.Equal(("prompt", "text", true), (descriptor.Inputs[0].Id, descriptor.Inputs[0].DataType, descriptor.Inputs[0].Required));
        Assert.Equal(("response", "text"), (descriptor.Outputs[0].Id, descriptor.Outputs[0].DataType));
        var agent = Assert.Single(descriptor.Properties);
        Assert.Equal(("agent", Editors.Agent, true, PropertyGroup.Basic), (agent.Id, agent.Editor, agent.Required, agent.Group));
    }

    private static void Configure(LlmChatWidget widget) => widget.Agent = new AgentRef("Agent");

    private static WidgetTestHarness<LlmChatWidget> Echo() => new WidgetTestHarness<LlmChatWidget>(Configure).WithAgent(TestAgents.On("Echo", "echo"));

    [Fact]
    public async Task Execute_AgentWithARole_UsesTheAssistantsConnectionAndTheAgentsRoleAndInstructions()
    {
        var client = new RecordingChatClient();

        // The assistant's own saved setup is no longer read at a run (DEC-172): an upgrade copies it into an agent.
        var assistants = new FakeAssistants(new AssistantSettings
        {
            Credential = new CredentialRef("Local"),
            Model = "llama3.2",
            Role = "teacher",
            SystemPrompt = "Ignored.",
            Temperature = 1.9,
            MaxOutputTokens = 9,
        });
        var harness = new WidgetTestHarness<LlmChatWidget>(
            w => w.Agent = new AgentRef("reviewer"),
            services => services
                .AddSingleton<IAssistantProvider>(assistants)
                .AddSingleton<IChatClientProvider>(new FakeChatClientProvider(credential => credential.Name == "Local" ? client : throw new InvalidOperationException())))
            .WithAgent(new AgentDefinition
            {
                Name = "Reviewer",
                Assistant = "Reviewing",
                Role = "critic",
                RoleDials = new Dictionary<string, string> { ["harshness"] = "5" },
                Instructions = "Answer in French.",
                Temperature = 0.1,
                MaxOutputTokens = 20,
            })
            .WithInput(w => w.Prompt, "My essay");

        await harness.RunAsync(Token);

        Assert.Equal(new AssistantRef("Reviewing"), Assert.Single(assistants.Requests));
        var system = client.Messages[0].Text;
        Assert.StartsWith(Core.Roles.RoleCatalog.Find("critic")!.Instructions, system, StringComparison.Ordinal);
        Assert.Contains("5 of 5", system, StringComparison.Ordinal);
        Assert.EndsWith("Answer in French.", system, StringComparison.Ordinal);
        Assert.DoesNotContain("Ignored.", system, StringComparison.Ordinal);
        Assert.Equal(("llama3.2", 0.1f, 20), (client.Options!.ModelId, client.Options.Temperature, client.Options.MaxOutputTokens));
    }

    [Fact]
    public async Task Execute_AgentWithItsOwnModel_AsksForThatModel()
    {
        var client = new RecordingChatClient();
        var harness = new WidgetTestHarness<LlmChatWidget>(Configure, services => services.AddSingleton<IChatClientProvider>(new FakeChatClientProvider(_ => client)))
            .WithAgent(TestAgents.On("Local", " qwen3:4b "))
            .WithInput(w => w.Prompt, "Hi");

        await harness.RunAsync(Token);

        Assert.Equal("qwen3:4b", client.Options!.ModelId);
    }

    private sealed class FakeAssistants(AssistantSettings settings) : IAssistantProvider
    {
        public List<AssistantRef> Requests { get; } = [];

        public Task<AssistantSettings> GetAsync(AssistantRef assistant, CancellationToken cancellationToken)
        {
            Requests.Add(assistant);
            return Task.FromResult(settings);
        }
    }
}
