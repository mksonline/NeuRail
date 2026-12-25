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
    /// <exception cref="ArgumentOutOfRangeException">A limit in <see cref="EngineOptions.WidgetTimeouts"/> is below 1, so a host stops at its start and not at the first run.</exception>
    public static IServiceCollection AddNeuRailEngine(this IServiceCollection services, EngineOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        options?.CheckWidgetTimeouts();
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton(options ?? new EngineOptions());
        services.TryAddSingleton<WorkflowValidator>();
        services.TryAddSingleton(provider => new StepCache(provider.GetRequiredService<TimeProvider>(), provider.GetRequiredService<EngineOptions>()));
        services.TryAddScoped<WorkflowRunner>();
        return services;
    }

    /// <summary>
    /// Lets widgets resolve <typeparamref name="TService"/> from <c>IWidgetContext.Services</c> (DEC-106). The service
    /// itself is registered as usual; this only lists its type. Widgets get <see langword="null"/> for every type that
    /// isn't listed, so list contracts made for widgets and never the database, a vault, a gate or the audit log.
    /// </summary>
    /// <typeparam name="TService">The service type, as widgets ask for it.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection, for chaining.</returns>
    public static IServiceCollection AddWidgetService<TService>(this IServiceCollection services)
        where TService : class => services.AddWidgetService(typeof(TService));

    /// <summary>Lets widgets resolve <paramref name="serviceType"/>; see <see cref="AddWidgetService{TService}"/>.</summary>
    /// <param name="services">The service collection.</param>
    /// <param name="serviceType">The service type, as widgets ask for it.</param>
    /// <returns>The service collection, for chaining.</returns>
    public static IServiceCollection AddWidgetService(this IServiceCollection services, Type serviceType)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(serviceType);
        if (!services.Any(descriptor => descriptor.ServiceType == typeof(WidgetServiceType) && descriptor.ImplementationInstance is WidgetServiceType listed && listed.Type == serviceType))
        {
            services.AddSingleton(new WidgetServiceType(serviceType));
        }

        return services;
    }
}
