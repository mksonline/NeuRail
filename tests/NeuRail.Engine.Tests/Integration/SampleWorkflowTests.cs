using NeuRail.Core.Catalog;
using NeuRail.Core.Runs;
using NeuRail.Core.Serialization;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.TestKit;
using NeuRail.Widgets.Inputs;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Engine.Tests.Integration;

/// <summary>
/// Iteration 1 · M2's demo: the sample workflows run end to end, from their files through the engine and the built-in
/// widgets, against the offline Echo model, wired the way a host wires them.
/// </summary>
public sealed class SampleWorkflowTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task HelloWorld_WithEcho_GreetsTheWorld()
    {
        var chatClients = new EchoChatClientProvider();

        var events = await RunAsync(Fixtures.HelloWorld, services => services.AddSingleton<IChatClientProvider>(chatClients));

        var result = Assert.Single(events.OfType<ResultPublished>());
        Assert.Equal("ECHO: Write a cheerful one-line hello to World.", result.Value);
        Assert.Equal("Greeting", result.Title);
        Assert.Equal(new CredentialRef("Local Ollama"), Assert.Single(chatClients.Requests));
        // The Agent card is a step that names the agent; the Hub it is linked to asks the model (DEC-173).
        Assert.Equal(["name", "greeting", "llm-agent", "llm"], events.OfType<WidgetSucceeded>().Select(succeeded => succeeded.WidgetId));

        // Echo repeats its prompt, which the step recommendations point out (FCH6003).
        var advice = Assert.Single(events.OfType<IssueRaised>());
        Assert.Equal(("llm", IssueCodes.OutputRepeatsInput), (advice.WidgetId, advice.Issue.Code));
        var completed = Assert.IsType<RunCompleted>(events[^1]);
        Assert.Equal(RunStatus.Succeeded, completed.Status);
        Assert.Empty(completed.Issues);
    }

    [Fact]
    public async Task HelloWorld_WithEcho_CountsTheModelStepsTokens()
    {
        // DEC-091: the engine counts what the model reports, here Echo's 4 characters per token, with no widget code.
        var events = await RunAsync(Fixtures.HelloWorld, services => services.AddSingleton<IChatClientProvider>(new EchoChatClientProvider()));

        var llm = events.OfType<WidgetSucceeded>().Single(step => step.WidgetId == "llm");
        var reply = "ECHO: Write a cheerful one-line hello to World.";
        Assert.Equal((reply.Length + 3) / 4, llm.Usage!.OutputTokens);
        Assert.True(llm.Usage.InputTokens >= ("Write a cheerful one-line hello to World.".Length + 3) / 4);
        Assert.All(events.OfType<WidgetSucceeded>().Where(step => step.WidgetId != "llm"), step => Assert.Null(step.Usage));
    }

    // DEC-137: Claude's client refuses a reply that was cut off, and says what it cost.
    [Fact]
    public async Task HelloWorld_ReplyRefusedAfterItCame_StillCountsItsTokens()
    {
        var model = new ScriptedChatClient().Reply(_ =>
        {
            var exception = new WidgetException("It was cut off.");
            exception.Data[nameof(UsageDetails)] = new UsageDetails { InputTokenCount = 11, OutputTokenCount = 22 };
            throw exception;
        });

        var events = await RunAsync(Fixtures.HelloWorld, services => services.AddSingleton<IChatClientProvider>(model));

        var failed = Assert.Single(events.OfType<WidgetFailed>());
        Assert.Equal(("It was cut off.", 11L, 22L), (failed.Message, failed.Usage!.InputTokens, failed.Usage.OutputTokens));
    }

    [Fact]
    public async Task DocumentSummary_WithEcho_SummarizesTheSampleDocument()
    {
        var sample = Fixtures.ReadFile(Fixtures.SampleDocument);
        var files = new InMemoryFileStore();
        files.Add(new FileRef("sample-md", Fixtures.SampleDocument), sample);

        var events = await RunAsync(Fixtures.DocumentSummary, services => services.AddSingleton<IFileStore>(files));

        var result = Assert.Single(events.OfType<ResultPublished>());
        // A Hub's answer has no blank space around it, as Chat's had none: the sample's last line break is gone.
        Assert.Equal("ECHO: Summarize in 3 bullets:\n" + sample.ReplaceLineEndings("\n").TrimEnd(), result.Value);
        Assert.Equal("Summary", result.Title);
        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
    }

    private static async Task<List<RunEvent>> RunAsync(string fixture, Action<IServiceCollection> addServices)
    {
        var read = ProjectSerializer.Read(Fixtures.Read(fixture));
        Assert.True(read.Succeeded, string.Join("; ", read.Issues.Select(issue => issue.Message)));

        var services = new ServiceCollection()
            .AddNeuRailWidgets(typeof(VariablesWidget).Assembly)
            .AddNeuRailEngine()
            .AddSingleton<IChatClientProvider>(new EchoChatClientProvider())
            .AddSingleton<IAssistantProvider>(new AssistantsByName()).AddWidgetService<IAssistantProvider>()
            .AddSingleton<IFileStore>(new InMemoryFileStore())
            .AddSingleton<IDocumentParser, PlainTextDocumentParser>()
            .AddSingleton<DocumentParserRegistry>().AddWidgetService<IChatClientProvider>().AddWidgetService<IFileStore>().AddWidgetService<DocumentParserRegistry>();
        addServices(services);
        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await using var scope = provider.CreateAsyncScope();
        var runner = scope.ServiceProvider.GetRequiredService<WorkflowRunner>();

        var events = new List<RunEvent>();
        await foreach (var runEvent in runner.RunAsync(read.Project!.Workflows[0], "workspace-1", RunOptions.Default with { Agents = read.Project.Configuration?.Agents ?? [] }, Token))
        {
            TestContext.Current.TestOutputHelper?.WriteLine(EngineHarness.Describe(runEvent));
            events.Add(runEvent);
        }

        return events;
    }
}
