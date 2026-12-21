using System.Collections.Concurrent;
using System.Reflection;
using MudBlazor;

namespace NeuRail.Web.Client.Components;

/// <summary>
/// Turns the Material icon name a widget declares, such as <c>[Widget(..., Icon = "SmartToy")]</c>, into the MudBlazor
/// icon to draw. A missing or unknown name gets <see cref="Fallback"/>.
/// </summary>
public static class WidgetIcons
{
    /// <summary>The icon of a widget without a known icon.</summary>
    public const string Fallback = Icons.Material.Filled.Extension;

    // Names come from the server's widget catalog, so the cache holds one entry per installed widget icon.
    private static readonly ConcurrentDictionary<string, string> Found = new(StringComparer.Ordinal);

    /// <summary>Finds a filled Material icon by name.</summary>
    /// <param name="name">The icon name, such as <c>SmartToy</c>.</param>
    /// <returns>The icon, or <see cref="Fallback"/>.</returns>
    public static string Find(string? name) =>
        string.IsNullOrEmpty(name)
            ? Fallback
            : Found.GetOrAdd(name, static key =>
                typeof(Icons.Material.Filled).GetField(key, BindingFlags.Public | BindingFlags.Static)?.GetValue(null) as string ?? Fallback);
}
