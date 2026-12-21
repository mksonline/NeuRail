using NeuRail.Web.Client.Api;
using MudBlazor.Services;

namespace NeuRail.Web.Client;

/// <summary>Registers the services the pages need, in the browser and on the server (which prerenders the pages).</summary>
public static class ClientServiceCollectionExtensions
{
    /// <summary>Adds MudBlazor, the typed API client for an app at <paramref name="baseAddress"/> and the user's preferences.</summary>
    /// <param name="services">The service collection.</param>
    /// <param name="baseAddress">The app's origin; API paths are relative to it.</param>
    /// <returns>The service collection, for chaining.</returns>
    public static IServiceCollection AddNeuRailClient(this IServiceCollection services, Uri baseAddress)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddMudServices();
        services.AddScoped(_ => new HttpClient { BaseAddress = baseAddress });
        services.AddScoped<NeuRailApi>();
        services.AddScoped<INeuRailApi>(provider => provider.GetRequiredService<NeuRailApi>());
        services.AddScoped<IEditorApi>(provider => provider.GetRequiredService<NeuRailApi>());
        services.AddScoped<IOntologyApi>(provider => provider.GetRequiredService<NeuRailApi>());
        services.AddScoped<Ontologies.OntologyMapLaunch>();
        services.AddSingleton<Editor.Properties.PropertyEditorRegistry>();
        services.AddScoped<UserPreferencesState>();
        services.AddSingleton(Editor.LiveCheckSettings.Default);
        return services;
    }
}
