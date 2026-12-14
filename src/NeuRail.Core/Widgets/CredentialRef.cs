namespace NeuRail.Core.Widgets;

/// <summary>
/// A reference to a credential by name. The server resolves the secret at run time, so secrets never become widget
/// properties and never appear in workflow files.
/// </summary>
/// <param name="Name">The credential name, for example <c>Local Ollama</c>.</param>
public readonly record struct CredentialRef(string Name)
{
    /// <summary>Whether no credential is selected.</summary>
    public bool IsEmpty => string.IsNullOrWhiteSpace(Name);

    /// <inheritdoc />
    public override string ToString() => Name ?? string.Empty;
}
