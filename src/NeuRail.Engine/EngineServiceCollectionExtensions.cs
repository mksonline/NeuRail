using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace NeuRail.Engine;

/// <summary>Registers the engine with dependency injection.</summary>
public static class EngineServiceCollectionExtensions
{
    /// <summary>
    /// Adds <see cref="WorkflowValidator"/> and the <see cref="StepCache"/> (singletons) and <see cref="WorkflowRunner"/> (scoped, so widgets get the
    /// services of the request that started the run), plus <see cref="TimeProvider.System"/> and the options unless
    /// they are already registered. The widget catalog comes from <c>AddNeuRailWidgets</c>.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="options">The engine's limits; the defaults when <see langword="null"/>.</param>
    /// <returns>The service collection, for chaining.</returns>
    public static IServiceCollection AddNeuRailEngine(this IServiceCollection services, EngineOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton(options ?? new EngineOptions());
        services.TryAddSingleton<WorkflowValidator>();
        services.TryAddSingleton(provider => new StepCache(provider.GetRequiredService<TimeProvider>(), provider.GetRequiredService<EngineOptions>()));
        services.TryAddScoped<WorkflowRunner>();
        return services;
    }
}
