using NeuRail.Core.Validation;

namespace NeuRail.Core.Ontology.Rules;

/// <summary>
/// Layer 3 (FCH72xx): the document doesn't disagree with itself: cardinalities, <c>is_a</c> cycles, identifiers,
/// aliases, and links that join a number to text.
/// </summary>
internal sealed class ContradictionRule : IOntologyRule
{
    public IEnumerable<ValidationIssue> Check(OntologyDocument document, OntologyValidationContext context)
    {
        var issues = new List<ValidationIssue>();
        foreach (var (name, slot) in document.Slots)
        {
            Cardinality(slot, $"slots.{name}", name, issues);
        }

        foreach (var (name, thing) in document.Classes)
        {
            foreach (var (slotName, usage) in thing.SlotUsage)
            {
                var path = $"classes.{name}.slot_usage.{slotName}";
                if (document.Slots.Find(slotName) is { } slot)
                {
                    Narrowing(slot, usage, path, $"{name}'s {slotName}", issues);
                    Cardinality(slot.Over(usage), path, $"{name}'s {slotName}", issues);
                }
                else
                {
                    Cardinality(usage, path, $"{name}'s {slotName}", issues);
                }
            }

            Identifiers(document, name, issues);
            Joins(document, context, name, thing, issues);
        }

        Cycles(document, issues);
        Aliases(document, issues);
        return issues;
    }

    private static void Cardinality(OntologySlot slot, string path, string what, List<ValidationIssue> issues)
    {
        if (slot.MinimumCardinality is { } min && slot.MaximumCardinality is { } max && min > max)
        {
            issues.Add(ValidationIssue.Error(
                IssueCodes.OntologyMinAboveMax,
                $"{what} needs at least {min} values but allows at most {max}.",
                "Lower minimum_cardinality or raise maximum_cardinality.").AtPath($"{path}.minimum_cardinality"));
        }

        if (slot.Multivalued == false && (slot.MaximumCardinality > 1 || slot.MinimumCardinality > 1))
        {
            issues.Add(ValidationIssue.Error(
                IssueCodes.OntologyCardinalityConflict,
                $"{what} holds one value (multivalued: false) but its cardinality allows more.",
                "Set multivalued: true, or keep the cardinality at 1.").AtPath($"{path}.multivalued"));
        }

        if (slot.Required == true && slot.MinimumCardinality == 0)
        {
            issues.Add(ValidationIssue.Error(
                IssueCodes.OntologyCardinalityConflict,
                $"{what} is required but its minimum_cardinality is 0.",
                "Set required: false, or raise minimum_cardinality to 1.").AtPath($"{path}.minimum_cardinality"));
        }

        if (slot.Identifier == true && slot.Multivalued == true)
        {
            issues.Add(ValidationIssue.Error(
                IssueCodes.OntologyIdentifierMultivalued,
                $"{what} identifies one thing, so it can't hold many values.",
                "Set multivalued: false, or stop using it as the identifier.").AtPath($"{path}.multivalued"));
        }
    }

    // slot_usage may only narrow a slot, never loosen it.
    private static void Narrowing(OntologySlot slot, OntologySlot usage, string path, string what, List<ValidationIssue> issues)
    {
        string? conflict =
            slot.Required == true && usage.Required == false ? "makes it optional where the slot is required"
            : slot.Multivalued == false && usage.Multivalued == true ? "allows many values where the slot holds one"
            : slot.MaximumCardinality is { } max && usage.MaximumCardinality > max ? $"allows {usage.MaximumCardinality} values where the slot allows {max}"
            : slot.MinimumCardinality is { } min && usage.MinimumCardinality < min ? $"needs {usage.MinimumCardinality} values where the slot needs {min}"
            : null;
        if (conflict is not null)
        {
            issues.Add(ValidationIssue.Error(
                IssueCodes.OntologyCardinalityConflict,
                $"{what} {conflict}: slot_usage can only narrow a slot.",
                "Change the slot itself, or narrow it instead.").AtPath(path));
        }
    }

    private static void Identifiers(OntologyDocument document, string name, List<ValidationIssue> issues)
    {
        var identifiers = document.SlotNamesOf(name).Where(slot => document.SlotOf(name, slot)?.Identifier == true).ToList();
        if (identifiers.Count > 1)
        {
            issues.Add(ValidationIssue.Error(
                IssueCodes.OntologyTwoIdentifiers,
                $"{name} has {identifiers.Count} identifiers ({string.Join(", ", identifiers)}); one identifies each thing.",
                "Keep identifier: true on one of them.").AtPath($"classes.{name}"));
        }
    }

    // A link is matched on its column against the target's identifier: a number never equals text.
    private static void Joins(OntologyDocument document, OntologyValidationContext context, string name, OntologyClass thing, List<ValidationIssue> issues)
    {
        var slots = document.SlotNamesOf(name);
        foreach (var slotName in slots)
        {
            if (document.SlotOf(name, slotName) is not { Range: { } target } link || !document.IsLink(link) || link.Annotation(OntologyAnnotations.Column) is not { } column)
            {
                continue;
            }

            var key = document.SlotNamesOf(target).Select(slot => document.SlotOf(target, slot)).FirstOrDefault(slot => slot?.Identifier == true)?.Range ?? document.DefaultRange;
            var own = ColumnRange(document, name, slots, column) ?? SuggestedRange(context.Suggested, thing, column);
            if (Kind(key) is { } keyKind && Kind(own) is { } ownKind && keyKind != ownKind)
            {
                issues.Add(ValidationIssue.Error(
                    IssueCodes.OntologyTypeMismatch,
                    $"The link {slotName} joins {name}'s column {column} ({own}) to {target}'s identifier ({key}): a {ownKind} never matches a {keyKind}.",
                    "Link on columns of the same kind, or fix the range of one of them.").AtPath(document.Slots.ContainsKey(slotName) ? $"slots.{slotName}" : $"classes.{name}.slot_usage.{slotName}"));
            }
        }
    }

    private static string? ColumnRange(OntologyDocument document, string className, IReadOnlyList<string> slots, string column) =>
        slots.Select(slot => (Name: slot, Slot: document.SlotOf(className, slot)))
            .Where(each => each.Slot is not null && !document.IsLink(each.Slot) && string.Equals(each.Slot.Annotation(OntologyAnnotations.Column) ?? each.Name, column, StringComparison.OrdinalIgnoreCase))
            .Select(each => each.Slot!.Range ?? document.DefaultRange)
            .FirstOrDefault();

    private static string? SuggestedRange(OntologyDocument? suggested, OntologyClass thing, string column)
    {
        var source = thing.Annotation(OntologyAnnotations.Source);
        var table = thing.Annotation(OntologyAnnotations.Table);
        if (suggested is null || source is null || table is null)
        {
            return null;
        }

        var found = suggested.Classes.FirstOrDefault(each =>
            string.Equals(each.Value.Annotation(OntologyAnnotations.Source), source, StringComparison.OrdinalIgnoreCase)
            && string.Equals(each.Value.Annotation(OntologyAnnotations.Table), table, StringComparison.OrdinalIgnoreCase));
        return found.Key is null ? null : ColumnRange(suggested, found.Key, suggested.SlotNamesOf(found.Key), column);
    }

    private static string? Kind(string? range) =>
        range is null ? null : OntologySymbols.NumberTypes.Contains(range) ? "number" : OntologySymbols.TextTypes.Contains(range) ? "text" : null;

    private static void Cycles(OntologyDocument document, List<ValidationIssue> issues)
    {
        var reported = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (name, _) in document.Classes)
        {
            var chain = new List<string> { name };
            for (var parent = document.Classes[name].IsA; parent is not null && document.Classes.TryGetValue(parent, out var next); parent = next.IsA)
            {
                if (parent == name)
                {
                    if (chain.TrueForAll(reported.Add))
                    {
                        issues.Add(ValidationIssue.Error(
                            IssueCodes.OntologyInheritanceCycle,
                            $"{string.Join(" → ", chain.Append(name))}: each is a kind of the next, which leads back to {name}.",
                            "Remove one is_a in the cycle.").AtPath($"classes.{name}.is_a"));
                    }

                    break;
                }

                if (chain.Contains(parent, StringComparer.Ordinal))
                {
                    break;
                }

                chain.Add(parent);
            }
        }
    }

    // Business words find one thing: an alias names one thing only, and isn't another thing's name.
    private static void Aliases(OntologyDocument document, List<ValidationIssue> issues)
    {
        var owners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in document.Classes.Keys)
        {
            owners[name] = name;
        }

        foreach (var (name, thing) in document.Classes)
        {
            for (var i = 0; i < thing.Aliases.Count; i++)
            {
                var alias = thing.Aliases[i];
                if (owners.TryGetValue(alias, out var owner) && !string.Equals(owner, name, StringComparison.Ordinal))
                {
                    issues.Add(ValidationIssue.Error(
                        IssueCodes.OntologyAliasReused,
                        document.Classes.ContainsKey(alias) && string.Equals(owner, alias, StringComparison.OrdinalIgnoreCase)
                            ? $"{name}'s alias {alias} is the name of another thing."
                            : $"The alias {alias} belongs to both {owner} and {name}.",
                        "Give each business word to one thing only.").AtPath($"classes.{name}.aliases[{i}]"));
                }
                else
                {
                    owners[alias] = name;
                }
            }
        }
    }
}
