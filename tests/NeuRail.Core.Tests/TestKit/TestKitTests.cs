using Microsoft.Extensions.AI;
using NeuRail.Core.Services;
using NeuRail.Core.Tests.SampleWidgets;
using NeuRail.Core.Widgets;
using NeuRail.TestKit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace NeuRail.Core.Tests.TestKit;

/// <summary>The test kit is shipped to widget authors, so its own behaviour is tested too.</summary>
public sealed class TestKitTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Files_AddedFile_CanBeRead()
    {
        var harness = new WidgetTestHarness<TextSourceWidget>();
        var file = harness.Files.Add("sample.md", "# Hello");

        await using var stream = await harness.Context.Services.GetRequiredService<IFileStore>().OpenReadAsync(file, Token);
        using var reader = new StreamReader(stream);

        Assert.Equal("sample.md", file.Name);
        Assert.Equal("# Hello", await reader.ReadToEndAsync(Token));
    }

    [Fact]
    public async Task Files_AddedUnderAReference_CanBeReadByIt()
    {
        var store = new InMemoryFileStore();

        var file = store.Add(new FileRef("sample-md", "sample.md"), "# Hi");

        await using var stream = await store.OpenReadAsync(file, Token);
        using var reader = new StreamReader(stream);
        Assert.Equal(new FileRef("sample-md", "sample.md"), file);
        Assert.Equal("# Hi", await reader.ReadToEndAsync(Token));
        Assert.ThrowsAny<ArgumentException>(() => store.Add(new FileRef("sample-md", "again.md"), "x"));
        Assert.ThrowsAny<ArgumentException>(() => store.Add(default(FileRef), "x"));
        Assert.Throws<ArgumentNullException>(() => store.Add(new FileRef("other", "other.md"), null!));
    }

    [Fact]
    public void Fixtures_SampleDocument_IsTheMarkdownTheDocumentSummaryLoads()
    {
        Assert.StartsWith("# NeuRail", Fixtures.ReadFile(Fixtures.SampleDocument), StringComparison.Ordinal);
        Assert.Contains("\"name\": \"sample.md\"", Fixtures.Read(Fixtures.DocumentSummary), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Files_UnknownOrEmptyReference_ThrowsFileNotFound()
    {
        var store = new InMemoryFileStore();

        await Assert.ThrowsAsync<FileNotFoundException>(() => store.OpenReadAsync(new FileRef("file-9", "missing.md"), Token));
        await Assert.ThrowsAsync<FileNotFoundException>(() => store.OpenReadAsync(default, Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.OpenReadAsync(default, new CancellationToken(canceled: true)));
    }

    [Fact]
    public async Task ChatClients_AnyCredential_AnswersWithEchoAndRecordsIt()
    {
        var harness = new WidgetTestHarness<TextSourceWidget>();
        var provider = harness.Context.Services.GetRequiredService<IChatClientProvider>();

        using var client = await provider.GetAsync(new CredentialRef("Local Ollama"), Token);

        var reply = await client.GetResponseAsync([new ChatMessage(ChatRole.User, "hi")], cancellationToken: Token);
        Assert.Equal(EchoChatClient.Prefix + "hi", reply.Text);
        Assert.Equal("hi", Assert.Single(Assert.Single(harness.ChatClients.Sent)).Text);
        Assert.Equal(new CredentialRef("Local Ollama"), Assert.Single(harness.ChatClients.Requests));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.GetAsync(default, new CancellationToken(canceled: true)));
    }

    [Fact]
    public void Harness_Always_ReadsTextDocuments()
    {
        var harness = new WidgetTestHarness<TextSourceWidget>();

        var parsers = harness.Context.Services.GetRequiredService<DocumentParserRegistry>();

        Assert.IsType<PlainTextDocumentParser>(parsers.Find("sample.md"));
    }

    [Fact]
    public void Harness_ConfigureServices_AddsServices()
    {
        var harness = new WidgetTestHarness<TextSourceWidget>(configureServices: services => services.AddSingleton(new Uri("http://localhost:11434")));

        Assert.Equal(new Uri("http://localhost:11434"), harness.Context.Services.GetRequiredService<Uri>());
        Assert.Equal(new RunInfo("test-run", "test-workspace", "test-widget"), harness.Context.Run);
    }

    [Fact]
    public void Context_NothingLinked_GivesDefaults()
    {
        var widget = new EverythingWidget();
        var harness = new WidgetTestHarness<EverythingWidget>();

        Assert.Null(harness.Context.Get(widget.Prompt));
        Assert.Empty(harness.Context.GetAll(widget.Context));
        Assert.False(harness.Context.TryGetOutput(widget.Response, out _));
        Assert.Null(harness.Output(w => w.Response));
    }

    [Fact]
    public void Context_NullPort_Throws()
    {
        var context = new WidgetTestHarness<TextSourceWidget>().Context;

        Assert.Throws<ArgumentNullException>(() => context.AddInput<string>(null!, "x"));
        Assert.Throws<ArgumentNullException>(() => context.Get<string>(null!));
        Assert.Throws<ArgumentNullException>(() => context.GetAll<string>(null!));
        Assert.Throws<ArgumentNullException>(() => context.Set<string>(null!, "x"));
        Assert.Throws<ArgumentNullException>(() => context.TryGetOutput<string>(null!, out _));
    }

    [Fact]
    public void Harness_NullSelectors_Throw()
    {
        var harness = new WidgetTestHarness<TextSourceWidget>();

        Assert.Throws<ArgumentNullException>(() => harness.WithInput<string>(null!, "x"));
        Assert.Throws<ArgumentNullException>(() => harness.Output<string>(null!));
    }

    [Fact]
    public void Logger_Always_CapturesMessagesAndIgnoresScopes()
    {
        var logger = new TestLogger();

        using (logger.BeginScope("scope"))
        {
            logger.LogWarning("Careful with {Thing}", "this");
        }

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Equal("Careful with this", entry.Message);
        Assert.True(logger.IsEnabled(LogLevel.Trace));
    }

    [Fact]
    public void RoundTrips_ValueChangedWhenSet_Fails()
    {
        var exception = Assert.Throws<WidgetAssertionException>(() => WidgetAssert.RoundTrips<ShoutingWidget>());

        Assert.Contains("changed its properties", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RoundTrips_UndefinedEnumValue_Fails()
    {
        var exception = Assert.Throws<WidgetAssertionException>(() => WidgetAssert.RoundTrips<EverythingWidget>(w => w.Tone = (Tone)42));

        Assert.Contains("couldn't read its own properties back", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Fixtures_UnknownName_Throws()
    {
        Assert.Throws<ArgumentException>(() => Fixtures.Read("missing"));
    }
}
