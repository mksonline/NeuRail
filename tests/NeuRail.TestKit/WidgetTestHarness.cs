using NeuRail.Core.Model;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.TestKit;

/// <summary>
/// Runs one widget in isolation (<c>docs/WIDGET_GUIDE.md</c> §2): configure it, give it inputs, execute it, then check
/// its outputs, published results and logs. Chat widgets get the Echo client, and file widgets an in-memory store and a
/// <see cref="DocumentParserRegistry"/> with the plain-text parser.
/// </summary>
/// <typeparam name="TWidget">The widget under test.</typeparam>
public sealed class WidgetTestHarness<TWidget>
    where TWidget : WidgetBase, new()
{
    /// <summary>Creates the widget and its services.</summary>
    /// <param name="configure">Sets the widget's properties.</param>
    /// <param name="configureServices">Adds or replaces services, for example a fake <see cref="IChatClientProvider"/>.</param>
    public WidgetTestHarness(Action<TWidget>? configure = null, Action<IServiceCollection>? configureServices = null)
    {
        Widget = new TWidget();
        configure?.Invoke(Widget);

        var services = new ServiceCollection()
            .AddSingleton<IFileStore>(Files)
            .AddSingleton<IChatClientProvider>(ChatClients)
            .AddSingleton<IProjectAgents>(Agents)
            .AddSingleton<IAssistantProvider>(new AssistantsByName())
            .AddSingleton(new DocumentParserRegistry([new PlainTextDocumentParser()]));
        configureServices?.Invoke(services);
        Context = new TestWidgetContext(services.BuildServiceProvider(), Logger, new RunInfo("test-run", "test-workspace", "test-widget"));
    }

    /// <summary>The project's agents (DEC-172): add the ones the widget names with <see cref="WithAgent"/>.</summary>
    public TestAgents Agents { get; } = new();

    /// <summary>The widget under test.</summary>
    public TWidget Widget { get; }

    /// <summary>The in-memory file store behind <see cref="IFileStore"/>.</summary>
    public InMemoryFileStore Files { get; } = new();

    /// <summary>The Echo provider behind <see cref="IChatClientProvider"/>.</summary>
    public EchoChatClientProvider ChatClients { get; } = new();

    /// <summary>Everything the widget logged.</summary>
    public TestLogger Logger { get; } = new();

    /// <summary>The context the widget runs with.</summary>
    public TestWidgetContext Context { get; }

    /// <summary>The results the widget published.</summary>
    public IReadOnlyList<PublishedResult> Published => Context.Published;

    /// <summary>The trace entries the widget raised (DEC-070).</summary>
    public IReadOnlyList<TraceEntry> Traces => Context.Traces;

    /// <summary>Adds a value to one of the widget's inputs.</summary>
    /// <typeparam name="T">The port's value type.</typeparam>
    /// <param name="port">Selects the input, for example <c>w =&gt; w.Prompt</c>.</param>
    /// <param name="value">The value.</param>
    /// <returns>This harness, for chaining.</returns>
    public WidgetTestHarness<TWidget> WithInput<T>(Func<TWidget, Input<T>> port, T value)
    {
        ArgumentNullException.ThrowIfNull(port);
        Context.AddInput(port(Widget), value);
        return this;
    }

    /// <summary>Adds a value to a named input ("+ input") of the widget.</summary>
    /// <typeparam name="T">The port's value type.</typeparam>
    /// <param name="port">Selects the input, for example <c>w =&gt; w.Input</c>.</param>
    /// <param name="name">The named input, for example <c>audience</c>.</param>
    /// <param name="value">The value.</param>
    /// <returns>This harness, for chaining.</returns>
    public WidgetTestHarness<TWidget> WithInput<T>(Func<TWidget, Input<T>> port, string name, T value)
    {
        ArgumentNullException.ThrowIfNull(port);
        Context.AddInput(port(Widget), name, value);
        return this;
    }

    /// <summary>Gives the project an agent, which a widget names in an agent property.</summary>
    /// <param name="agent">The agent.</param>
    /// <returns>This harness.</returns>
    public WidgetTestHarness<TWidget> WithAgent(AgentDefinition agent)
    {
        Agents.Add(agent);
        return this;
    }

    /// <summary>Runs the widget through <see cref="WidgetBase.RunAsync"/>, with every check a real run has.</summary>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <returns>A task that completes when the widget has finished.</returns>
    public Task RunAsync(CancellationToken cancellationToken = default) => Widget.RunAsync(Context, cancellationToken);

    /// <summary>Gets the value the widget set on an output.</summary>
    /// <typeparam name="T">The port's value type.</typeparam>
    /// <param name="port">Selects the output, for example <c>w =&gt; w.Text</c>.</param>
    /// <returns>The value, or <see langword="default"/> when the widget didn't set it.</returns>
    public T? Output<T>(Func<TWidget, Output<T>> port)
    {
        ArgumentNullException.ThrowIfNull(port);
        return Context.TryGetOutput(port(Widget), out var value) ? value : default;
    }
}
