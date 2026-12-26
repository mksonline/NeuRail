using NeuRail.Core.Descriptors;
using NeuRail.Core.Expressions;
using NeuRail.Core.References;
using NeuRail.Core.Validation;

namespace NeuRail.Web.Client.Editor;

/// <summary>
/// Checks an Expression field while it is typed (R1.49, DEC-046, Q8): its syntax and the names it uses. It reads the
/// expression with Core's parser (<see cref="Expression.Analyze"/>), the one the engine evaluates with, so the editor
/// and the engine always agree; then it checks the names against the workspace and the canvas. It never evaluates
/// anything.
/// </summary>
public static class ExpressionCheck
{
    /// <summary>The longest expression, in characters (<see cref="ExpressionLanguage.MaxLength"/>).</summary>
    public const int MaxLength = ExpressionLanguage.MaxLength;

    private const int MaxProblems = 3;

    /// <summary>The functions expressions can call (<see cref="ExpressionLanguage.Functions"/>).</summary>
    public static IReadOnlySet<string> Functions => ExpressionLanguage.Functions;

    /// <summary>Checks an expression.</summary>
    /// <param name="property">The Expression field.</param>
    /// <param name="expression">The expression; empty is fine.</param>
    /// <param name="names">The workspace's names, to flag unknown variables.</param>
    /// <param name="set">The variables the workflow sets while it runs, which count as known.</param>
    /// <param name="steps">The labels (or ids) of the widgets on the canvas, for <c>steps.&lt;label&gt;</c>.</param>
    /// <returns>Up to three issues, each with what to do; empty when it looks right.</returns>
    public static IReadOnlyList<ValidationIssue> Check(
        PropertyDescriptor property, string? expression, WorkspaceNames names, IReadOnlySet<string> set, IEnumerable<string> steps)
    {
        ArgumentNullException.ThrowIfNull(property);
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(set);
        ArgumentNullException.ThrowIfNull(steps);
        var text = expression ?? string.Empty;
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var analysis = Expression.Analyze(text);
        var problems = analysis.Problems.Select(problem => ReferenceRules.Unreadable(property, problem)).ToList();
        if (names.Loaded)
        {
            var known = names.AllVariables;
            problems.AddRange(analysis.Variables
                .Where(name => !known.Contains(name) && !set.Contains(name))
                .Select(name => ReferenceRules.Missing(ReferenceSyntax.Variable, name).AtPath(property.Id)));
        }

        var labels = new HashSet<string>(steps, StringComparer.OrdinalIgnoreCase);
        problems.AddRange(analysis.Steps
            .Where(step => !labels.Contains(step))
            .Select(step => ValidationIssue.Error(IssueCodes.InvalidExpression, $"steps.{step}: no widget on the canvas has the label or id {step}.").AtPath(property.Id)));
        return problems.Take(MaxProblems).ToList();
    }
}
