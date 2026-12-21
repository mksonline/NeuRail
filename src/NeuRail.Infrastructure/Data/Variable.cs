namespace NeuRail.Infrastructure.Data;

/// <summary>
/// A workspace variable (R1.38, owner decision Q18): a name that widget text refers to as <c>$var:Name</c>, either
/// static, with a value typed at design time, or runtime, with no value until a run sets one (M7). Values are not
/// secret; secrets belong in API Keys (DEC-031).
/// </summary>
public sealed class Variable : IWorkspaceOwned
{
    /// <summary>The longest name; the name rule lives with the reference parser.</summary>
    public const int MaxNameLength = 64;

    /// <summary>The longest static value.</summary>
    public const int MaxValueLength = 4000;

    /// <summary>The variable id.</summary>
    public Guid Id { get; set; }

    /// <inheritdoc />
    public Guid WorkspaceId { get; set; }

    /// <summary>The name, unique in the workspace whatever its case (the column compares without case).</summary>
    public required string Name { get; set; }

    /// <summary>Whether a run sets the value (<see langword="true"/>) or it is typed at design time.</summary>
    public bool IsRuntime { get; set; }

    /// <summary>A static variable's value, possibly empty; always <see langword="null"/> for a runtime variable.</summary>
    public string? Value { get; set; }

    /// <summary>When the variable was created (UTC).</summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>When the variable last changed (UTC).</summary>
    public DateTime UpdatedAt { get; set; }
}
