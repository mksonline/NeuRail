using System.Reflection;
using NeuRail.Core.Data;
using NeuRail.Core.Serialization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace NeuRail.Core.Catalog;

/// <summary>Registers widget assemblies with dependency injection.</summary>
public static class WidgetServiceCollectionExtensions
{
    /// <summary>
    /// Adds every widget class in <paramref name="assembly"/> to the <see cref="IWidgetCatalog"/>, and every public
    /// non-abstract <see cref="IWidgetMigration"/> with a parameterless constructor as a migration (DEC-099). Call it once
    /// per widget assembly; the catalog is built, and every widget checked, when it is first resolved.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="assembly">An assembly that contains widget classes.</param>
    /// <returns>The service collection, for chaining.</returns>
    public static IServiceCollection AddNeuRailWidgets(this IServiceCollection services, Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(assembly);
        services.AddSingleton(new WidgetAssembly(assembly));
        services.TryAddSingleton(DataTypeRegistry.Default);
        services.TryAddSingleton<IWidgetCatalog>(provider => WidgetCatalog.FromAssemblies(
            provider.GetServices<WidgetAssembly>().Select(registration => registration.Assembly).Distinct(),
            provider.GetRequiredService<DataTypeRegistry>()));
        foreach (var type in assembly.GetExportedTypes().Where(type =>
            type is { IsClass: true, IsAbstract: false } && typeof(IWidgetMigration).IsAssignableFrom(type) && type.GetConstructor(Type.EmptyTypes) is not null))
        {
            services.TryAddEnumerable(ServiceDescriptor.Singleton(typeof(IWidgetMigration), type));
        }

        return services;
    }

    /// <summary>One assembly registered with <see cref="AddNeuRailWidgets"/>.</summary>
    /// <param name="Assembly">The assembly.</param>
    private sealed record WidgetAssembly(Assembly Assembly);
}
