using NeuRail.Core.Data;
using NeuRail.Core.Validation;

namespace NeuRail.Core.Ontology.Rules;

/// <summary>
/// Sensitivity (FCH76xx, spec §5.5b): a label below Confidential on a detail whose name looks personal is a lowering, which needs <c>neurail.sensitivity_override</c> with a reason (FCH7602), and every
/// override keeps a warning while it stands (FCH7601). Both are part of the document's check, so no setting can
/// suppress them.
/// </summary>
internal sealed class SensitivityRule : IOntologyRule
{
    public IEnumerable<ValidationIssue> Check(OntologyDocument document, OntologyValidationContext context)
    {
        var issues = new List<ValidationIssue>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (thing, definition) in document.Classes)
        {
            foreach (var detail in document.SlotNamesOf(thing))
            {
                if (document.SlotOf(thing, detail) is not { } slot || document.IsLink(slot))
                {
                    continue;
                }

                var inUsage = definition.SlotUsage.Find(detail) is { } usage
                    && (usage.Annotations.ContainsKey(OntologyAnnotations.Sensitivity) || usage.Annotations.ContainsKey(OntologyAnnotations.SensitivityOverride));
                var path = inUsage ? $"classes.{thing}.slot_usage.{detail}" : $"slots.{detail}";
                if (seen.Add(path))
                {
                    Check(inUsage ? $"{thing}'s {detail}" : detail, detail, slot, path, issues);
                }
            }
        }

        foreach (var (name, slot) in document.Slots)
        {
            if (seen.Add($"slots.{name}"))
            {
                Check(name, name, slot, $"slots.{name}", issues);
            }
        }

        return issues;
    }

    /// <summary>What NeuRail suggests for a detail without a label: Confidential when its name or column looks personal, else Internal.</summary>
    internal static Sensitivity Suggested(string detail, OntologySlot slot) =>
        SensitivityHints.IsSensitiveName(detail) || SensitivityHints.IsSensitiveName(slot.Annotation(OntologyAnnotations.Column))
            ? Sensitivity.Confidential
            : Sensitivity.Internal;

    private static void Check(string what, string detail, OntologySlot slot, string path, List<ValidationIssue> issues)
    {
        var label = OntologySensitivity.Label(slot);
        if (slot.Annotations.Find(OntologyAnnotations.SensitivityOverride) is not { } value)
        {
            if (label is { } stated && stated < Sensitivity.Confidential && Suggested(detail, slot) == Sensitivity.Confidential)
            {
                issues.Add(ValidationIssue.Error(
                    IssueCodes.SensitivityLoweredWithoutReason,
                    $"{what} is labelled {Name(stated)}, below confidential, without a reason.",
                    "Lower it on the Data Map's 🔒, which asks why, or add neurail.sensitivity_override with from and reason.")
                    .AtPath($"{path}.annotations.{OntologyAnnotations.Sensitivity}"));
            }

            return;
        }

        var from = value.Entries.Find("from")?.Text;
        var reason = value.Entries.Find("reason")?.Text?.Trim();
        var at = $"{path}.annotations.{OntologyAnnotations.SensitivityOverride}";
        issues.Add(ValidationIssue.Warning(
            IssueCodes.SensitivityLowered,
            $"{what}'s sensitivity was lowered{(from is null ? string.Empty : $" from {from}")} to {Name(label ?? Sensitivity.Internal)}{(string.IsNullOrEmpty(reason) ? "." : $": {reason}")}",
            "This stays visible to reviewers while the override stands. Raise it again, or keep the reason current.").AtPath(at));
        if (string.IsNullOrEmpty(reason))
        {
            issues.Add(ValidationIssue.Error(
                IssueCodes.SensitivityLoweredWithoutReason,
                $"{what}'s sensitivity was lowered without a reason.",
                "Add reason under neurail.sensitivity_override, such as: reason: \"Only test data\".").AtPath(at));
        }
    }

    private static string Name(Sensitivity label) => label.ToString().ToLowerInvariant();
}
