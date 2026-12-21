namespace NeuRail.Core.Model;

/// <summary>A port on a widget instance, written in links as <c>"&lt;widgetId&gt;.&lt;portId&gt;"</c>.</summary>
/// <param name="WidgetId">The id of the widget instance.</param>
/// <param name="PortId">The id of the port on that widget, for example <c>prompt</c>.</param>
public readonly record struct PortAddress(string WidgetId, string PortId)
{
    /// <summary>Parses a link end such as <c>"llm.prompt"</c>.</summary>
    /// <param name="value">The text to parse.</param>
    /// <param name="address">The parsed address when the method returns <see langword="true"/>.</param>
    /// <returns><see langword="true"/> when <paramref name="value"/> is a valid widget id, one dot and a valid port id.</returns>
    public static bool TryParse(string? value, out PortAddress address)
    {
        address = default;
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        var dot = value.IndexOf('.', StringComparison.Ordinal);
        if (dot < 0)
        {
            return false;
        }

        var widgetId = value[..dot];
        var portId = value[(dot + 1)..];
        if (!Identifiers.IsValidId(widgetId) || !Identifiers.IsValidPortId(portId))
        {
            return false;
        }

        address = new PortAddress(widgetId, portId);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => $"{WidgetId}.{PortId}";
}
