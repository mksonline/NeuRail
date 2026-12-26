using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using NeuRail.Core.Model;
using NeuRail.Core.Validation;

namespace NeuRail.Core.Serialization;

/// <summary>
/// Reads and writes project files. It is the one serializer behind storage, export and import, so they can't drift
/// apart (<c>docs/ARCHITECTURE.md</c> §5, <c>docs/WORKFLOW_FORMAT.md</c>).
/// </summary>
public static class ProjectSerializer
{
    private static readonly JsonTypeInfo<ProjectDocument> WriteTypeInfo = JsonReading.CanonicalTypeInfo<ProjectDocument>();

    /// <summary>
    /// Writes <paramref name="project"/> in the canonical form: one property per line, two-space indentation,
    /// <c>\n</c> line endings, a final newline, fields in format order and no <see langword="null"/> values. Reading
    /// the result and writing it again gives the same text.
    /// </summary>
    /// <param name="project">The project to write.</param>
    /// <returns>The project file's text.</returns>
    public static string Write(ProjectDocument project)
    {
        ArgumentNullException.ThrowIfNull(project);
        return JsonSerializer.Serialize(project, WriteTypeInfo) + "\n";
    }

    /// <summary>
    /// Reads a project file. Comments and trailing commas are accepted; size and nesting are limited. Every problem is
    /// reported as a <see cref="ValidationIssue"/> rather than an exception.
    /// </summary>
    /// <param name="json">The file's text.</param>
    /// <param name="options">Limits to apply; <see cref="ProjectReadOptions.Default"/> when <see langword="null"/>.</param>
    /// <returns>The project when the file has no errors, and every issue found.</returns>
    public static ProjectReadResult Read(string json, ProjectReadOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(json);
        var issues = new List<ValidationIssue>();
        options ??= ProjectReadOptions.Default;
        if (!JsonReading.TryParse(json, options, issues, out var root))
        {
            return new ProjectReadResult(null, issues);
        }

        ProjectStructureValidator.Validate(root, issues, options);
        options.CapIssues(issues);
        if (issues.Exists(issue => issue.Severity == IssueSeverity.Error))
        {
            return new ProjectReadResult(null, issues);
        }

        var project = root!.Deserialize(NeuRailJsonContext.Default.ProjectDocument)!;
        if (options.Migrations.Count > 0)
        {
            // The agents an upgrade makes of widgets' own settings join the file's own (DEC-172).
            var context = new MigrationContext(project.Configuration?.Agents, options.SavedSetups);
            project = project with
            {
                Workflows = [.. project.Workflows.Select((workflow, index) =>
                    WidgetMigrations.Apply(workflow, options.Migrations, issues, context, options.MaxWidgetsPerWorkflow, $"workflows[{index}]."))],
            };
            if (context.Made.Count > 0)
            {
                project = project with { Configuration = (project.Configuration ?? new ProjectConfiguration()) with { Agents = context.Agents } };
            }

            options.CapIssues(issues);
        }

        return new ProjectReadResult(project, issues);
    }
}
