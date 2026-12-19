using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Ontology;
using NeuRail.Core.Validation;

namespace NeuRail.Web.Api;

/// <summary>
/// An ontology's check as a file for review tools (spec §5.5b): SARIF 2.1.0, which code-scanning tools read, or plain
/// JSON. Lowered sensitivity labels (FCH7601) are always in it, since they can't be suppressed. It holds names, messages
/// and positions only: never values from the data.
/// </summary>
internal static class OntologyCheckReport
{
    /// <summary>The SARIF version written.</summary>
    public const string SarifVersion = "2.1.0";

    /// <summary>The SARIF 2.1.0 schema.</summary>
    public const string SarifSchema = "https://json.schemastore.org/sarif-2.1.0.json";

    /// <summary>The report as SARIF 2.1.0.</summary>
    /// <param name="file">The ontology's file name, which locations point to.</param>
    /// <param name="issues">The issues, each with where it was written when known.</param>
    /// <returns>The SARIF log, indented.</returns>
    public static string Sarif(string file, IReadOnlyList<(ValidationIssue Issue, OntologySpan? Span)> issues)
    {
        var rules = new JsonArray();
        foreach (var code in issues.Select(each => each.Issue.Code).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            rules.Add(new JsonObject
            {
                ["id"] = code,
                ["shortDescription"] = new JsonObject { ["text"] = issues.First(each => each.Issue.Code == code).Issue.Message },
                ["helpUri"] = "https://github.com/mksonline/NeuRail/blob/main/docs/WORKFLOW_FORMAT.md",
            });
        }

        var results = new JsonArray();
        foreach (var (issue, span) in issues)
        {
            var location = new JsonObject
            {
                ["physicalLocation"] = new JsonObject
                {
                    ["artifactLocation"] = new JsonObject { ["uri"] = file },
                    ["region"] = span is { } at
                        ? new JsonObject { ["startLine"] = at.Line, ["startColumn"] = at.Column, ["endLine"] = at.EndLine, ["endColumn"] = at.EndColumn }
                        : new JsonObject { ["startLine"] = 1 },
                },
            };
            if (issue.Path is { Length: > 0 } path)
            {
                location["logicalLocations"] = new JsonArray(new JsonObject { ["fullyQualifiedName"] = path, ["kind"] = "member" });
            }

            var result = new JsonObject
            {
                ["ruleId"] = issue.Code,
                ["level"] = Level(issue.Severity),
                ["message"] = new JsonObject { ["text"] = issue.Message },
                ["locations"] = new JsonArray(location),
            };
            if (issue.Recommendation is { Length: > 0 } recommendation)
            {
                result["properties"] = new JsonObject { ["recommendation"] = recommendation };
            }

            results.Add(result);
        }

        var log = new JsonObject
        {
            ["$schema"] = SarifSchema,
            ["version"] = SarifVersion,
            ["runs"] = new JsonArray(new JsonObject
            {
                ["tool"] = new JsonObject
                {
                    ["driver"] = new JsonObject
                    {
                        ["name"] = "NeuRail ontology check",
                        ["informationUri"] = "https://github.com/mksonline/NeuRail",
                        ["rules"] = rules,
                    },
                },
                ["results"] = results,
            }),
        };
        return log.ToJsonString(Indented);
    }

    /// <summary>The report as plain JSON: the file and its issues.</summary>
    /// <param name="file">The ontology's file name.</param>
    /// <param name="issues">The issues, each with where it was written when known.</param>
    /// <returns>The JSON, indented.</returns>
    public static string Json(string file, IReadOnlyList<(ValidationIssue Issue, OntologySpan? Span)> issues) =>
        JsonSerializer.Serialize(
            new
            {
                file,
                issues = issues.Select(each => new
                {
                    code = each.Issue.Code,
                    severity = Level(each.Issue.Severity),
                    message = each.Issue.Message,
                    recommendation = each.Issue.Recommendation,
                    path = each.Issue.Path,
                    line = each.Span?.Line,
                    column = each.Span?.Column,
                }),
            },
            Indented);

    private static readonly JsonSerializerOptions Indented = new(JsonSerializerOptions.Web) { WriteIndented = true };

    private static string Level(IssueSeverity severity) => severity switch
    {
        IssueSeverity.Error => "error",
        IssueSeverity.Warning => "warning",
        _ => "note",
    };
}
