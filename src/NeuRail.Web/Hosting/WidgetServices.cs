using NeuRail.Core.Data;
using NeuRail.Core.Services;
using NeuRail.Engine;

namespace NeuRail.Web.Hosting;

/// <summary>
/// The services widgets may resolve from <c>IWidgetContext.Services</c> (DEC-106): the one list to review. Every
/// entry is a contract declared in <c>NeuRail.Core</c> for widgets. The database, the vaults, the tool gate, the
/// audit log, the artifact workspace, the service provider and Infrastructure's own types are not here, so a widget
/// that asks for one gets nothing. A new widget service is one line here.
/// </summary>
internal static class WidgetServices
{
    /// <summary>The widget service types, in name order.</summary>
    public static IReadOnlyList<Type> Types { get; } =
    [
        typeof(DataTypeRegistry),
        typeof(DocumentParserRegistry),
        typeof(IAssistantProvider),
        typeof(IAudioEncoder),
        typeof(IChatClientProvider),
        typeof(IChatSession),
        typeof(IDataTableSource),
        typeof(IDeckWriter),
        typeof(IDocumentStores),
        typeof(IDocumentWriter),
        typeof(IFileStore),
        typeof(IFrameRenderer),
        typeof(IKnowledgeSearch),
        typeof(IOntologies),
        typeof(ISpeechEngines),
        typeof(ISpreadsheetWriter),
        typeof(IStoryboardFileReader),
        typeof(IToolCatalog),
        typeof(IToolRunner),
        typeof(IVideoEncoder),
        typeof(IWidgetHttp),
        typeof(IWorkbookReader),
    ];

    /// <summary>Lists <see cref="Types"/> as widget services.</summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection, for chaining.</returns>
    public static IServiceCollection AddNeuRailWidgetServices(this IServiceCollection services)
    {
        foreach (var type in Types)
        {
            services.AddWidgetService(type);
        }

        return services;
    }
}
