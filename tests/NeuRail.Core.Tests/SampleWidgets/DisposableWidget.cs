using NeuRail.Core.Widgets;

namespace NeuRail.Core.Tests.SampleWidgets;

/// <summary>A widget that holds something to release: it counts its <see cref="Dispose"/> calls and can fail in it or in its run.</summary>
[Widget("test.disposable", "Disposable", "Testing")]
public sealed class DisposableWidget : WidgetBase, IDisposable
{
    /// <summary>Gets how often the widget was disposed.</summary>
    public int Disposals { get; private set; }

    /// <summary>Gets or sets a value indicating whether the run fails.</summary>
    public bool FailRun { get; set; }

    /// <summary>Gets or sets a value indicating whether <see cref="Dispose"/> throws.</summary>
    public bool FailDispose { get; set; }

    /// <inheritdoc />
    public void Dispose()
    {
        Disposals++;
        if (FailDispose)
        {
            throw new InvalidOperationException("Cleanup broke.");
        }
    }

    /// <inheritdoc />
    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken) =>
        FailRun ? throw new WidgetException("Run broke.", "Try again.") : Task.CompletedTask;
}

/// <summary>A widget with asynchronous cleanup, which the run prefers over <see cref="IDisposable"/>.</summary>
[Widget("test.async-disposable", "Async Disposable", "Testing")]
public sealed class AsyncDisposableWidget : WidgetBase, IAsyncDisposable, IDisposable
{
    /// <summary>Gets which cleanup ran.</summary>
    public string Cleanup { get; private set; } = string.Empty;

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        Cleanup += "async";
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public void Dispose() => Cleanup += "sync";

    /// <inheritdoc />
    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken) => Task.CompletedTask;
}
