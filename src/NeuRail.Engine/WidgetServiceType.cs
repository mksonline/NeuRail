namespace NeuRail.Engine;

/// <summary>
/// One service type widgets may resolve from <c>IWidgetContext.Services</c> (DEC-106). The host registers one per type
/// with <see cref="EngineServiceCollectionExtensions.AddWidgetService{TService}"/>; a type that isn't listed resolves to
/// <see langword="null"/> for a widget, whatever the host's container holds.
/// </summary>
/// <param name="type">The service type, as widgets ask for it.</param>
public sealed class WidgetServiceType(Type type)
{
    /// <summary>The service type, as widgets ask for it.</summary>
    public Type Type { get; } = type ?? throw new ArgumentNullException(nameof(type));
}
