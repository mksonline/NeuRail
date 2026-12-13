using Flowchemy.Core.Descriptors;
using Flowchemy.Engine;
using Flowchemy.Infrastructure.Readiness;

namespace Flowchemy.Web.Runs;

/// <summary>Checks a widget's <c>[Requires]</c> entries with the <see cref="EnvironmentDetector"/> (R1.54).</summary>
/// <param name="environment">The detector.</param>
internal sealed class RequirementChecker(EnvironmentDetector environment) : IRequirementChecker
{
    /// <inheritdoc />
    public async Task<RequirementProblem?> CheckAsync(RequirementDescriptor requirement, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(requirement);
        var status = await environment.FindAsync(requirement.Component, cancellationToken).ConfigureAwait(false);
        var name = status?.Component.Name ?? requirement.Component;
        var install = status?.Component.Install ?? $"Install {requirement.Component} on the server.";
        var alternative = requirement.Alternative is { Length: > 0 } other ? $" Or: {other}" : string.Empty;
        if (status is not { Found: true })
        {
            return new RequirementProblem($"{name} isn't installed on this server{(requirement.Purpose is { } purpose ? $"; it {purpose}" : string.Empty)}.", install + alternative);
        }

        return EnvironmentDetector.Meets(status.Version, requirement.MinVersion)
            ? null
            : new RequirementProblem($"{name} {status.Version} is older than the {requirement.MinVersion} this widget needs.", $"Update {name}.{alternative}");
    }
}
