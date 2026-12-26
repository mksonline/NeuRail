using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;

namespace NeuRail.Web.Client.Tests.TestDoubles;

/// <summary>
/// Acts on the screen as a user does: one thing after another. bUnit's <c>cut.Find(…).Click()</c> can return before the
/// click has run, or find an element a render then replaces, when the component is still busy. Here the element is found
/// and used on the renderer's own thread, and the test waits for that. What the handler awaits can still come later.
/// </summary>
internal static class RenderedComponentExtensions
{
    /// <summary>Finds an element and acts on it, with nothing rendered in between.</summary>
    /// <typeparam name="TComponent">The component.</typeparam>
    /// <param name="cut">The rendered component.</param>
    /// <param name="selector">Which element.</param>
    /// <param name="act">What to do with it, such as a click.</param>
    public static void On<TComponent>(this IRenderedComponent<TComponent> cut, string selector, Action<IElement> act)
        where TComponent : IComponent => cut.On(screen => act(screen.Find(selector)));

    /// <summary>Acts on the screen with nothing rendered in between.</summary>
    /// <typeparam name="TComponent">The component.</typeparam>
    /// <param name="cut">The rendered component.</param>
    /// <param name="act">What to do.</param>
    public static void On<TComponent>(this IRenderedComponent<TComponent> cut, Action<IRenderedComponent<TComponent>> act)
        where TComponent : IComponent => cut.InvokeAsync(() => act(cut)).GetAwaiter().GetResult();

    /// <summary>Opens the widget panel's groups, which are collapsed when a project loads (R9.15), and acts on a widget.</summary>
    /// <typeparam name="TComponent">The component.</typeparam>
    /// <param name="cut">The rendered component.</param>
    /// <param name="typeId">The widget's type.</param>
    /// <param name="act">What to do with it, such as a click.</param>
    public static void OnWidget<TComponent>(this IRenderedComponent<TComponent> cut, string typeId, Action<IElement> act)
        where TComponent : IComponent
    {
        cut.OpenGroups();
        cut.On($"[data-widget='{typeId}']", act);
    }

    /// <summary>Opens every group of the widget panel.</summary>
    /// <typeparam name="TComponent">The component.</typeparam>
    /// <param name="cut">The rendered component.</param>
    public static void OpenGroups<TComponent>(this IRenderedComponent<TComponent> cut)
        where TComponent : IComponent
    {
        while (cut.FindAll(".category-header[aria-expanded='false']").Count > 0)
        {
            cut.On(screen => screen.FindAll(".category-header[aria-expanded='false']")[0].Click());
        }
    }
}
