namespace NeuRail.Infrastructure.Data;

/// <summary>
/// Sample data pinned on one output port of a workflow's widget (R3.24, DEC-091). Kept outside the workflow JSON, so
/// exports, templates and the Marketplace never carry it; editor runs with <i>Use pins</i> on take it instead of running
/// the widget. The value is stored masked: secrets redacted, Confidential table cells as <c>••••</c>.
/// </summary>
public sealed class PinRecord : IWorkspaceOwned
{
    /// <summary>The longest pinned value, in characters (256 KB of text).</summary>
    public const int MaxValueLength = 256 * 1024;

    /// <summary>The most pins one workflow keeps.</summary>
    public const int MaxPerWorkflow = 20;

    /// <summary>The longest widget, workflow or port id (<c>Identifiers</c>).</summary>
    public const int MaxIdLength = 64;

    /// <summary>Gets or sets the row id.</summary>
    public Guid Id { get; set; }

    /// <inheritdoc />
    public Guid WorkspaceId { get; set; }

    /// <summary>Gets or sets the project.</summary>
    public Guid ProjectId { get; set; }

    /// <summary>Gets or sets the workflow's id within the project.</summary>
    public required string WorkflowId { get; set; }

    /// <summary>Gets or sets the widget's id.</summary>
    public required string WidgetId { get; set; }

    /// <summary>Gets or sets the output port's id.</summary>
    public required string PortId { get; set; }

    /// <summary>Gets or sets the value's data type: <c>text</c> or <c>table</c>.</summary>
    public required string DataType { get; set; }

    /// <summary>Gets or sets the value: the text itself, or a table as JSON (<c>PinValues</c>).</summary>
    public required string Value { get; set; }

    /// <summary>Gets or sets when the pin was last set (UTC).</summary>
    public DateTime UpdatedAt { get; set; }
}
