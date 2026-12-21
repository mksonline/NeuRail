using NeuRail.Core.Catalog;
using NeuRail.Core.Runs;
using NeuRail.Engine.Tests.SampleWidgets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using static NeuRail.Engine.Tests.Workflows;

namespace NeuRail.Engine.Tests;

public sealed class EngineServiceCollectionExtensionsTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void AddNeuRailEngine_Defaults_RegistersSingletonsAndAScopedRunner()
    {
        using var provider = new ServiceCollection().AddNeuRailWidgets(typeof(WhoWidget).Assembly).AddNeuRailEngine().BuildServiceProvider(validateScopes: true);
        using var first = provider.CreateScope();
        using var second = provider.CreateScope();

        Assert.NotSame(first.ServiceProvider.GetRequiredService<WorkflowRunner>(), second.ServiceProvider.GetRequiredService<WorkflowRunner>());
        Assert.Same(provider.GetRequiredService<WorkflowValidator>(), provider.GetRequiredService<WorkflowValidator>());
        Assert.Same(TimeProvider.System, provider.GetRequiredService<TimeProvider>());
        Assert.Equal(new EngineOptions(), provider.GetRequiredService<EngineOptions>());
    }

    [Fact]
    public void AddNeuRailEngine_ExistingClockAndOptions_KeepsThem()
    {
        var time = new FakeTimeProvider();
        var options = new EngineOptions { MaxWidgetsPerRun = 5 };

        using var provider = new ServiceCollection().AddSingleton<TimeProvider>(time).AddWidgetService<TimeProvider>().AddNeuRailEngine(options).AddNeuRailEngine().BuildServiceProvider();

        Assert.Same(time, provider.GetRequiredService<TimeProvider>());
        Assert.Same(options, provider.GetRequiredService<EngineOptions>());
    }

    [Fact]
    public async Task AddNeuRailEngine_RunnerInAScope_GivesWidgetsTheScopesServices()
    {
        var services = new ServiceCollection()
            .AddNeuRailWidgets(typeof(WhoWidget).Assembly)
            .AddNeuRailEngine()
            .AddScoped(_ => new Uri("http://scoped.test")).AddWidgetService<Uri>();
        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await using var scope = provider.CreateAsyncScope();
        var runner = scope.ServiceProvider.GetRequiredService<WorkflowRunner>();

        var events = new List<RunEvent>();
        await foreach (var runEvent in runner.RunAsync(Workflow([Node("me", "test.who")]), "workspace-9", Token))
        {
            events.Add(runEvent);
        }

        Assert.Equal("workspace-9/me http://scoped.test/", Assert.Single(events.OfType<ResultPublished>()).Value);
    }

    [Fact]
    public void AddNeuRailEngine_NullServices_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => EngineServiceCollectionExtensions.AddNeuRailEngine(null!));
    }
}
