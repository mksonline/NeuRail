using NeuRail.Core.Model;
using NeuRail.Core.Validation;

namespace NeuRail.Core.Serialization;

/// <summary>The outcome of reading a project file: the project when it has no errors, and every issue found.</summary>
/// <param name="Project">The project, or <see langword="null"/> when <paramref name="Issues"/> contains an error.</param>
/// <param name="Issues">Every issue found, in the order found; warnings and information don't block.</param>
public sealed record ProjectReadResult(ProjectDocument? Project, IReadOnlyList<ValidationIssue> Issues)
{
    /// <summary>Whether the file was read without errors; <see cref="Project"/> is then set.</summary>
    public bool Succeeded => Project is not null;
}
