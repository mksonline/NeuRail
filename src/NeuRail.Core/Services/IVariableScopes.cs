using NeuRail.Core.Variables;

namespace NeuRail.Core.Services;

/// <summary>
/// The variables a widget with its own rows can read (R9.9, DEC-161). Widgets get it through
/// <c>IWidgetContext.Services</c>; it never gives an API key.
/// </summary>
public interface IVariableScopes
{
    /// <summary>Finds a variable of the project or of the workspace, whatever is closer.</summary>
    /// <param name="source"><see cref="VariableSource.Project"/> or <see cref="VariableSource.Workspace"/>.</param>
    /// <param name="name">The name, ignoring case.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The value, or <see langword="null"/> when there is none.</returns>
    ValueTask<string?> FindAsync(VariableSource source, string name, CancellationToken cancellationToken);

    /// <summary>Fills in the <c>$var:</c> names of a text with the closest values there are at this moment.</summary>
    /// <param name="text">The text.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The filled text.</returns>
    /// <exception cref="Widgets.WidgetException">A name has no value.</exception>
    ValueTask<string> FillAsync(string text, CancellationToken cancellationToken);
}
