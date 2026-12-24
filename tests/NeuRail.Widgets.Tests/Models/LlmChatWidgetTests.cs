using NeuRail.Core.Descriptors;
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
        var harness = new WidgetTestHarness<LlmChatWidget>(Configure).WithInput(w => w.Prompt, "Hello");

        await harness.RunAsync(Token);

        Assert.Equal("ECHO: Hello", harness.Output(w => w.Response));
        Assert.Equal(new CredentialRef("Echo"), Assert.Single(harness.ChatClients.Requests));
    }

    [Fact]
    public async Task Execute_EverySetting_IsSentToTheModel()
    {
        var client = new RecordingChatClient();
        var harness = new WidgetTestHarness<LlmChatWidget>(
            w =>
            {
                w.Credential = new CredentialRef("Local Ollama");
                w.Model = "llama3.2";
                w.SystemPrompt = "Be brief.";
                w.Temperature = 0.2;
                w.MaxOutputTokens = 50;
            },
            services => services.AddSingleton<IChatClientProvider>(new FakeChatClientProvider(_ => client)))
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
    public async Task Execute_NoSystemPrompt_SendsOnlyThePromptWithTheDefaults(string? systemPrompt)
    {
        var client = new RecordingChatClient();
        var harness = new WidgetTestHarness<LlmChatWidget>(
            w =>
            {
                Configure(w);
                w.SystemPrompt = systemPrompt;
            },
            services => services.AddSingleton<IChatClientProvider>(new FakeChatClientProvider(_ => client)))
            .WithInput(w => w.Prompt, "Hello");

        await harness.RunAsync(Token);

        Assert.Equal(ChatRole.User, Assert.Single(client.Messages).Role);
        Assert.Equal(0.7f, client.Options!.Temperature);
        Assert.Null(client.Options.MaxOutputTokens);
    }

    [Fact]
    public async Task Execute_ProviderRefusesTheCredential_FailsWithItsMessage()
    {
        var harness = new WidgetTestHarness<LlmChatWidget>(
            Configure,
            services => services.AddSingleton<IChatClientProvider>(new FakeChatClientProvider(
                credential => throw new WidgetException($"No credential is named \"{credential.Name}\".", "Create it under Credentials."))))
            .WithInput(w => w.Prompt, "Hello");

        var exception = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Equal("No credential is named \"Echo\".", exception.Message);
        Assert.Equal("Create it under Credentials.", exception.Recommendation);
    }

    [Fact]
    public async Task Execute_NoPromptLinked_FailsAsAMissingInput()
    {
        var exception = await Assert.ThrowsAsync<WidgetException>(() => new WidgetTestHarness<LlmChatWidget>(Configure).RunAsync(Token));

        Assert.Equal("The input \"Prompt\" has no value.", exception.Message);
    }

    [Fact]
    public async Task Execute_NoModel_FailsAsRequired()
    {
        var harness = new WidgetTestHarness<LlmChatWidget>(w => w.Credential = new CredentialRef("Echo")).WithInput(w => w.Prompt, "Hello");

        var exception = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Equal("\"Model\" is required without an assistant.", exception.Message);
    }

    [Fact]
    public async Task Execute_TemperatureOutOfRange_FailsWithTheRange()
    {
        var harness = new WidgetTestHarness<LlmChatWidget>(w =>
        {
            Configure(w);
            w.Temperature = 3;
        }).WithInput(w => w.Prompt, "Hello");

        var exception = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Equal("\"Temperature\" must be a number from 0 to 2.", exception.Message);
    }

    [Fact]
    public async Task Execute_Cancelled_Throws()
    {
        var harness = new WidgetTestHarness<LlmChatWidget>(Configure).WithInput(w => w.Prompt, "Hello");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => harness.RunAsync(new CancellationToken(canceled: true)));
    }

    [Fact]
    public void Widget_WithEverySetting_RoundTripsThroughJson() =>
        WidgetAssert.RoundTrips<LlmChatWidget>(w =>
        {
            w.Credential = new CredentialRef("Local Ollama");
            w.Model = "llama3.2";
            w.SystemPrompt = "Be brief.";
            w.Temperature = 1.5;
            w.MaxOutputTokens = 256;
        });

    [Fact]
    public void Descriptor_Always_KeepsTheTuningUnderAdditionalParameters()
    {
        var descriptor = WidgetDescriptor.Create<LlmChatWidget>();

        Assert.Equal(("flowchemy.llm-chat", "LLM Chat", "Models", "SmartToy"), (descriptor.TypeId, descriptor.Name, descriptor.Category, descriptor.Icon));
        Assert.Equal(("prompt", "text", true), (descriptor.Inputs[0].Id, descriptor.Inputs[0].DataType, descriptor.Inputs[0].Required));
        Assert.Equal(("response", "text"), (descriptor.Outputs[0].Id, descriptor.Outputs[0].DataType));
        Assert.Equal(
            ["assistant", "credential", "model", "role", "roleDials", "systemPrompt", "temperature", "maxOutputTokens"],
            descriptor.Properties.Select(property => property.Id));
        Assert.Equal(
            [PropertyGroup.Basic, PropertyGroup.Basic, PropertyGroup.Basic, PropertyGroup.Basic, PropertyGroup.Advanced, PropertyGroup.Advanced, PropertyGroup.Advanced, PropertyGroup.Advanced],
            descriptor.Properties.Select(property => property.Group));
        Assert.Equal(
            [Editors.Assistant, Editors.Credential, Editors.Text, Editors.Role, Editors.RoleDials],
            descriptor.Properties.Take(5).Select(property => property.Editor));
        Assert.All(descriptor.Properties, property => Assert.False(property.Required));
        var temperature = descriptor.Properties[6];
        Assert.Equal(0, temperature.Min);
        Assert.Equal(2, temperature.Max);
        Assert.Equal(0.7, temperature.Default!.GetValue<double>());
    }

    private static void Configure(LlmChatWidget widget)
    {
        widget.Credential = new CredentialRef("Echo");
        widget.Model = "echo";
    }
    [Fact]
    public async Task Execute_Assistant_UsesItsSetupRoleAndPrompt()
    {
        var client = new RecordingChatClient();
        var assistants = new FakeAssistants(new AssistantSettings
        {
            Credential = new CredentialRef("Local"),
            Model = "llama3.2",
            Role = "critic",
            RoleDials = new Dictionary<string, string> { ["harshness"] = "5" },
            SystemPrompt = "Answer in French.",
            Temperature = 0.1,
            MaxOutputTokens = 20,
        });
        var harness = new WidgetTestHarness<LlmChatWidget>(
            w =>
            {
                w.Assistant = new AssistantRef("Reviewer");
                w.SystemPrompt = "Be brief.";
            },
            services => services
                .AddSingleton<IAssistantProvider>(assistants)
                .AddSingleton<IChatClientProvider>(new FakeChatClientProvider(credential => credential.Name == "Local" ? client : throw new InvalidOperationException())))
            .WithInput(w => w.Prompt, "My essay");

        await harness.RunAsync(Token);

        Assert.Equal(new AssistantRef("Reviewer"), Assert.Single(assistants.Requests));
        var system = client.Messages[0].Text;
        Assert.StartsWith(Core.Roles.RoleCatalog.Find("critic")!.Instructions, system, StringComparison.Ordinal);
        Assert.Contains("5 of 5", system, StringComparison.Ordinal);
        Assert.EndsWith("Answer in French.\n\nBe brief.", system, StringComparison.Ordinal);
        Assert.Equal(("llama3.2", 0.1f, 20), (client.Options!.ModelId, client.Options.Temperature, client.Options.MaxOutputTokens));
    }

    [Fact]
    public async Task Execute_RoleOnTheWidget_OverridesTheAssistantsRole()
    {
        var client = new RecordingChatClient();
        var assistants = new FakeAssistants(new AssistantSettings { Credential = new CredentialRef("Local"), Model = "m", Role = "critic" });
        var harness = new WidgetTestHarness<LlmChatWidget>(
            w =>
            {
                w.Assistant = new AssistantRef("Reviewer");
                w.Role = "teacher";
            },
            services => services
                .AddSingleton<IAssistantProvider>(assistants)
                .AddSingleton<IChatClientProvider>(new FakeChatClientProvider(_ => client)))
            .WithInput(w => w.Prompt, "Fractions");

        await harness.RunAsync(Token);

        Assert.StartsWith(Core.Roles.RoleCatalog.Find("teacher")!.Instructions, client.Messages[0].Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_AssistantAndAModel_SaysToChooseOne()
    {
        var widget = new LlmChatWidget { Assistant = new AssistantRef("Reviewer"), Model = "llama3.2" };

        var issues = WidgetValidator.Validate(widget);

        Assert.Equal([("assistant", "Clear the assistant"), ("model", "Clear the model")], issues.Select(issue => (issue.Path!, issue.Fix!.Label)));
        Assert.All(issues, issue => Assert.Equal("Choose an assistant, or a connection and a model, not both.", issue.Message));
    }

    [Fact]
    public void Validate_UnknownRole_PointsAtTheRole()
    {
        var widget = new LlmChatWidget { Assistant = new AssistantRef("Reviewer"), Role = "wizard" };

        Assert.Equal("role", Assert.Single(WidgetValidator.Validate(widget)).Path);
    }

    [Fact]
    public void Widget_WithAssistantRoleAndDials_RoundTripsThroughJson() =>
        WidgetAssert.RoundTrips<LlmChatWidget>(w =>
        {
            w.Assistant = new AssistantRef("Reviewer");
            w.Role = "critic";
            w.RoleDials = new() { ["harshness"] = "4" };
        });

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
