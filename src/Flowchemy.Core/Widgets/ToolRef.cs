namespace Flowchemy.Core.Widgets;

/// <summary>
/// A reference to a workspace tool by name (R1.37, DEC-033): a script in PowerShell or Python that the administrator
/// added. Workflow files store the name only, so an export carries no script; the engine runs the tool through
/// <see cref="Services.IToolRunner"/>.
/// </summary>
/// <param name="Name">The tool's name, as shown on the Tools page.</param>
public readonly record struct ToolRef(string Name)
{
    /// <summary>Whether no tool is chosen.</summary>
    public bool IsEmpty => string.IsNullOrWhiteSpace(Name);

    /// <inheritdoc />
    public override string ToString() => Name ?? string.Empty;
}
