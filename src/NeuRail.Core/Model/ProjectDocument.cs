using System.Text.Json.Serialization;

namespace NeuRail.Core.Model;

/// <summary>
/// A NeuRail project: a named container of workflows and the unit of storage, import and export
/// (<c>*.flowchemy.json</c>, described in <c>docs/WORKFLOW_FORMAT.md</c>).
/// </summary>
public sealed record ProjectDocument
{
    /// <summary>
    /// The value of <see cref="Format"/> in every NeuRail project file. It keeps the Flowchemy name on purpose (DEC-061),
    /// like the <c>flowchemy.*</c> widget type ids, the <c>.flowchemy.json</c> extension and the schema file name, so older
    /// exports import unchanged.
    /// </summary>
    public const string FormatName = "flowchemy.project";

    /// <summary>The format version this version of NeuRail writes, and the newest it reads.</summary>
    public const int CurrentFormatVersion = 1;

    /// <summary>The longest <see cref="Category"/> a project may have.</summary>
    public const int MaxCategoryLength = 50;

    /// <summary>
    /// The JSON Schema that exports reference, so editors can validate the file as you type. Import doesn't check it: files
    /// that point to the repository's old name, <c>mksonline/Flowchemy</c>, import unchanged, and GitHub redirects their link
    /// (DEC-062).
    /// </summary>
    public const string SchemaUrl = "https://raw.githubusercontent.com/mksonline/NeuRail/main/docs/schema/flowchemy-project.schema.json";

    /// <summary>Optional JSON Schema reference; an editor hint only.</summary>
    [JsonPropertyName("$schema")]
    public string? Schema { get; init; }

    /// <summary>Identifies the file as a NeuRail project; always <see cref="FormatName"/>.</summary>
    public string Format { get; init; } = FormatName;

    /// <summary>The version of the document structure (see <see cref="CurrentFormatVersion"/>).</summary>
    public int FormatVersion { get; init; } = CurrentFormatVersion;

    /// <summary>The project name, 1 to 100 characters.</summary>
    public required string Name { get; init; }

    /// <summary>An optional description of the project.</summary>
    public string? Description { get; init; }

    /// <summary>
    /// An optional category, such as <c>Demos</c>, at most <see cref="MaxCategoryLength"/> characters (R1.13, Q16).
    /// </summary>
    public string? Category { get; init; }

    /// <summary>The project's Configuration (R1.24); optional, and left out of the file when empty.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ProjectConfiguration? Configuration { get; init; }

    /// <summary>When the file was exported, as an ISO 8601 UTC timestamp; informational and ignored on import.</summary>
    public string? ExportedAt { get; init; }

    /// <summary>The application that exported the file; informational and ignored on import.</summary>
    public string? ExportedBy { get; init; }

    /// <summary>The project's workflows; a valid project has at least one.</summary>
    public IReadOnlyList<WorkflowDocument> Workflows { get; init; } = [];
}
