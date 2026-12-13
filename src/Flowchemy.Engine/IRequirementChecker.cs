using Flowchemy.Core.Descriptors;

namespace Flowchemy.Engine;

/// <summary>
/// Checks a widget's <c>[Requires]</c> entries against the machine (R1.54, DEC-051). The host registers one; without it
/// the engine runs every widget. A widget whose required component is missing fails with FCH5008, so only its own branch
/// stops: the rest of the workflow runs, and designing is never blocked.
/// </summary>
public interface IRequirementChecker
{
    /// <summary>Checks one requirement.</summary>
    /// <param name="requirement">The requirement.</param>
    /// <param name="cancellationToken">Cancels the check.</param>
    /// <returns>Why it isn't met, or <see langword="null"/> when it is.</returns>
    Task<RequirementProblem?> CheckAsync(RequirementDescriptor requirement, CancellationToken cancellationToken);
}

/// <summary>Why a requirement isn't met.</summary>
/// <param name="Message">What is missing, such as "LibreOffice isn't installed on this server."</param>
/// <param name="Recommendation">What to do: install it, or the widget's alternative.</param>
public sealed record RequirementProblem(string Message, string Recommendation);
