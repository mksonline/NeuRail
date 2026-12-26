namespace NeuRail.Core.Widgets;

/// <summary>
/// A widget whose text has <c>{name}</c> placeholders that its named inputs fill (R9.6), such as Brief. Only the workflow
/// knows what is linked, so the engine warns of a placeholder nothing fills (FCH3006), and Check hands the editor the
/// text as the next widget gets it.
/// </summary>
public interface IPlaceholderWidget
{
    /// <summary>The input whose links and named inputs fill the placeholders.</summary>
    Port PlaceholderInput { get; }

    /// <summary>The property that holds the text, for issue paths.</summary>
    string PlaceholderProperty { get; }

    /// <summary>The names the named inputs must fill, each once; not <c>input</c>, which the plain links fill.</summary>
    IReadOnlyList<string> Placeholders { get; }

    /// <summary>The whole text the widget gives, with the placeholders and <c>$var:</c> names left as written.</summary>
    /// <returns>The text; it runs nothing and reads nothing.</returns>
    string Preview();
}
