using NeuRail.Core.Data;
using NeuRail.Core.Tests.SampleWidgets;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.TestKit;
using NeuRail.TestKit.SampleWidgets;
using Microsoft.Extensions.Logging;

namespace NeuRail.Core.Tests.Widgets;

public sealed class WidgetBaseTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void Constructor_Always_GivesPortsTheirIds()
    {
        var widget = new EverythingWidget();

        Assert.Equal("prompt", widget.Prompt.Id);
        Assert.Equal("context", widget.Context.Id);
        Assert.Equal("response", widget.Response.Id);
        Assert.Equal("response", widget.Response.ToString());
        Assert.Equal(typeof(IReadOnlyList<Document>), widget.Context.ValueType);
        Assert.Equal(typeof(string), widget.Response.ValueType);
    }

    [Fact]
    public async Task RunAsync_WithValue_EmitsValueAndLogsTiming()
    {
        var harness = new WidgetTestHarness<TextSourceWidget>(w => w.Value = "Hello");

        await harness.RunAsync(Token);

        Assert.Equal("Hello", harness.Output(w => w.Text));
        var finished = Assert.Single(harness.Logger.Entries);
        Assert.Equal(LogLevel.Debug, finished.Level);
        Assert.Equal(1001, finished.EventId.Id);
    }

    [Fact]
    public async Task RunAsync_InputsLinked_ReadsThem()
    {
        var harness = new WidgetTestHarness<EverythingWidget>(w => w.Title = "Answer")
            .WithInput(w => w.Prompt, "Hi")
            .WithInput(w => w.Context, [new Document("a.md", "A")])
            .WithInput(w => w.Context, [new Document("b.md", "B"), new Document("c.md", "C")]);

        await harness.RunAsync(Token);

        Assert.Equal("Hi x3 (3 documents)", harness.Output(w => w.Response));
        Assert.Equal(new PublishedResult("Answer", "Title"), Assert.Single(harness.Published));
    }

    [Fact]
    public async Task RunAsync_OptionalInputMissing_Runs()
    {
        var harness = new WidgetTestHarness<EverythingWidget>().WithInput(w => w.Prompt, "Hi");

        await harness.RunAsync(Token);

        Assert.Equal("Hi x3 (0 documents)", harness.Output(w => w.Response));
    }

    [Fact]
    public void WidgetException_Code_IsOptional()
    {
        // R4.15: a failure may carry a code; one without is a plain widget failure.
        Assert.Null(new WidgetException("Nope.").Code);
        Assert.Null(new WidgetException("Nope.", "Try again.", new InvalidOperationException()).Code);
        Assert.Equal("FCH6010", new WidgetException("Gone.", "Make it again.") { Code = IssueCodes.FileLinkBroken }.Code);
    }

    [Fact]
    public void WidgetException_Property_IsOptional()
    {
        // R7.12, DEC-157: a failure may name the property it is about; one without is about the widget, as before.
        Assert.Null(new WidgetException("Nope.").Property);
        Assert.Null(new WidgetException("Nope.", "Try again.", new InvalidOperationException()) { Code = "ACME1" }.Property);
        Assert.Equal("condition", new WidgetException("Not true or false.", "Write a comparison.") { Property = "condition" }.Property);
    }

    [Fact]
    public async Task RunAsync_RequiredInputMissing_ThrowsWithRecommendation()
    {
        var harness = new WidgetTestHarness<EverythingWidget>();

        var exception = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Equal("The input \"Prompt\" has no value.", exception.Message);
        Assert.Equal("Link an upstream widget to it.", exception.Recommendation);
        Assert.Equal(IssueCodes.RequiredInputNotLinked, exception.Code);
    }

    [Fact]
    public async Task RunAsync_RequiredPropertyEmpty_Throws()
    {
        var harness = new WidgetTestHarness<EverythingWidget>(w => w.Credential = default).WithInput(w => w.Prompt, "Hi");

        var exception = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Equal("\"Connection\" is required.", exception.Message);
        Assert.NotNull(exception.Recommendation);
        Assert.Equal(IssueCodes.RequiredPropertyMissing, exception.Code);
        Assert.Equal("credential", exception.Property);
    }

    [Fact]
    public async Task RunAsync_PropertyOutOfRange_Throws()
    {
        var harness = new WidgetTestHarness<EverythingWidget>(w => w.Count = 11).WithInput(w => w.Prompt, "Hi");

        var exception = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Equal("\"Count\" must be a number from 1 to 10.", exception.Message);
        Assert.Equal(IssueCodes.InvalidPropertyValue, exception.Code);
    }

    [Fact]
    public async Task RunAsync_ValidateReportsError_Throws()
    {
        var harness = new WidgetTestHarness<ValidatingWidget>(w => w.Template = "fail");

        var exception = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Equal("The template can't be \"fail\".", exception.Message);
    }

    [Fact]
    public async Task RunAsync_ValidateReportsWarningOnly_Runs()
    {
        var harness = new WidgetTestHarness<ValidatingWidget>();

        await harness.RunAsync(Token);

        Assert.Single(harness.Logger.Entries);
    }

    [Fact]
    public async Task RunAsync_UnexpectedException_WrapsItAndLogsTheReference()
    {
        var harness = new WidgetTestHarness<FailingWidget>();

        var exception = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.StartsWith("Failing failed unexpectedly (reference: ", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("internal detail", exception.Message, StringComparison.Ordinal);
        Assert.NotNull(exception.Recommendation);
        Assert.IsType<InvalidOperationException>(exception.InnerException);

        var logged = Assert.Single(harness.Logger.Entries);
        Assert.Equal(LogLevel.Error, logged.Level);
        Assert.Equal(1002, logged.EventId.Id);
        Assert.Same(exception.InnerException, logged.Exception);
        var reference = exception.Message[^10..^2];
        Assert.Contains(reference, logged.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunAsync_ExpectedFailure_PassesThroughUnchanged()
    {
        var harness = new WidgetTestHarness<RefusingWidget>();

        var exception = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Equal("Nope.", exception.Message);
        Assert.Equal("Try something else.", exception.Recommendation);
        Assert.Empty(harness.Logger.Entries);
    }

    [Fact]
    public async Task RunAsync_CancellationNobodyAskedFor_IsAnUnexpectedFailure()
    {
        var harness = new WidgetTestHarness<TimingOutWidget>();

        var exception = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.IsType<TaskCanceledException>(exception.InnerException);
    }

    [Fact]
    public async Task RunAsync_CancelledWhileRunning_ThrowsOperationCanceled()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var harness = new WidgetTestHarness<WaitingWidget>();

        var run = harness.RunAsync(cancellation.Token);
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.Empty(harness.Logger.Entries);
    }

    [Fact]
    public async Task RunAsync_AlreadyCancelled_ThrowsBeforeRunning()
    {
        var harness = new WidgetTestHarness<TextSourceWidget>();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => harness.RunAsync(new CancellationToken(canceled: true)));

        Assert.Null(harness.Output(w => w.Text));
    }

    [Fact]
    public async Task RunAsync_NullContext_Throws()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() => new TextSourceWidget().RunAsync(null!, Token));
    }

    [Fact]
    public async Task RunAsync_DisposableWidget_IsDisposedAfterTheRun()
    {
        var harness = new WidgetTestHarness<DisposableWidget>();

        await harness.RunAsync(Token);

        Assert.Equal(1, harness.Widget.Disposals);
    }

    [Fact]
    public async Task RunAsync_DisposableWidgetFails_IsStillDisposed()
    {
        var harness = new WidgetTestHarness<DisposableWidget>(w => w.FailRun = true);

        var exception = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Equal("Run broke.", exception.Message);
        Assert.Equal(1, harness.Widget.Disposals);
    }

    [Fact]
    public async Task RunAsync_DisposeThrows_LogsAWarningAndKeepsTheRunsOutcome()
    {
        var harness = new WidgetTestHarness<DisposableWidget>(w => w.FailDispose = true);

        await harness.RunAsync(Token);

        var warning = Assert.Single(harness.Logger.Entries, entry => entry.EventId.Id == 1003);
        Assert.Equal(LogLevel.Warning, warning.Level);
        Assert.Equal("Cleanup broke.", warning.Exception!.Message);
    }

    [Fact]
    public async Task RunAsync_AsyncDisposableWidget_UsesOnlyTheAsyncCleanup()
    {
        var harness = new WidgetTestHarness<AsyncDisposableWidget>();

        await harness.RunAsync(Token);

        Assert.Equal("async", harness.Widget.Cleanup);
    }

    [Fact]
    public void GetNamed_ContextThatDoesNotOverrideIt_GivesNoValues()
    {
        IWidgetContext context = new MinimalContext();

        Assert.Empty(context.GetNamed(new Input<string>()));
    }

    [Fact]
    public void IsLinked_ContextThatCantTell_SaysEveryOutputIsLinked()
    {
        IWidgetContext context = new MinimalContext();

        Assert.True(context.IsLinked(new Output<string>()));
    }

    [Fact]
    public void Validate_NotOverridden_FindsNothing()
    {
        Assert.Empty(new TextSourceWidget().Validate());
    }

    // A context written before GetNamed existed: the interface's default keeps it compiling and working.
    private sealed class MinimalContext : IWidgetContext
    {
        public IServiceProvider Services => throw new NotSupportedException();

        public ILogger Logger => throw new NotSupportedException();

        public RunInfo Run => throw new NotSupportedException();

        public T? Get<T>(Input<T> port) => default;

        public IReadOnlyList<T> GetAll<T>(Input<T> port) => [];

        public void Set<T>(Output<T> port, T value)
        {
        }

        public void Publish<T>(T value, string? title = null)
        {
        }
    }
}
