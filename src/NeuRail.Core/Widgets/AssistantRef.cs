namespace NeuRail.Core.Widgets;

/// <summary>
/// A reference to an assistant by name (R1.36, DEC-030): a saved model setup of the workspace, made of a credential, a
/// model, an optional role and system prompt, and limits. The server resolves it at run time through
/// <see cref="Services.IAssistantProvider"/>, so workflow files carry only the name.
/// </summary>
/// <param name="Name">The assistant's name, for example <c>Local Llama (concise)</c>.</param>
public readonly record struct AssistantRef(string Name)
{
    /// <summary>Whether no assistant is selected.</summary>
    public bool IsEmpty => string.IsNullOrWhiteSpace(Name);

    /// <inheritdoc />
    public override string ToString() => Name ?? string.Empty;
}
