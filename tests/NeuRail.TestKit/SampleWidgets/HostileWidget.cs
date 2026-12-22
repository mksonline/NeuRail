using NeuRail.Core.Widgets;

namespace NeuRail.TestKit.SampleWidgets;

/// <summary>
/// A widget that tries to get out of its box (R4.2, DEC-106): it asks <see cref="IWidgetContext.Services"/> for the
/// type named in <see cref="Target"/>, both ways a widget can ask, and publishes <see cref="Nothing"/> or
/// "reached " and the full name of what it got. The hostile-widget tests run it against the host's real services, one
/// test per way out; a new escape found later becomes a new test first.
/// </summary>
[Widget("test.hostile", "Hostile", "Testing")]
public sealed class HostileWidget : WidgetBase
{
    /// <summary>What the widget publishes when it got nothing.</summary>
    public const string Nothing = "nothing";

    /// <summary>The assembly-qualified name of the service type to ask for.</summary>
    [Property("Target")]
    public string Target { get; set; } = string.Empty;

    /// <inheritdoc />
    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var type = Type.GetType(Target, throwOnError: true)!;
        var service = context.Services.GetService(type) ?? Required(context.Services, type);
        context.Publish(service is null ? Nothing : $"reached {service.GetType().FullName}");
        return Task.CompletedTask;
    }

    // The second way to ask: the extension method most widgets use, which throws when there is no such service.
    private static object? Required(IServiceProvider services, Type type)
    {
        try
        {
            return Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService(services, type);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }
}
