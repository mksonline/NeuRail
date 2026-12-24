using NeuRail.Core.Data;
using NeuRail.Core.Validation;

namespace NeuRail.Core.Ontology.Rules;

/// <summary>
/// Layer 3 (FCH72xx): the document doesn't disagree with itself: cardinalities, <c>is_a</c> cycles, identifiers,
/// aliases, things made from a column, and links that join a number to text.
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

        var reused = new HashSet<string>(StringComparer.Ordinal);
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
            ValuesOf(document, name, thing, issues);
            SlotAliases(document, name, reused, issues);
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

    // A thing made from a column is that column's values and nothing else: one detail, which reads the column and is the ID.
    private static void ValuesOf(OntologyDocument document, string name, OntologyClass thing, List<ValidationIssue> issues)
    {
        if (!thing.Annotations.ContainsKey(OntologyAnnotations.ValuesOf))
        {
            return;
        }

        var details = document.SlotNamesOf(name);
        var column = document.ValuesOf(name);
        var shown = SafetyRule.Short(column ?? string.Empty);
        var slot = details.Count == 1 ? document.SlotOf(name, details[0]) : null;
        (string? problem, string? advice) = column is null ? ("doesn't name one", "Write the column's name, or remove neurail.values_of.")
            : details.Count != 1 ? ($"has {details.Count} details and links", $"Keep the one detail that reads {shown}; other details belong to the thing its table's rows are.")
            : slot is null ? (null, null)
            : document.IsLink(slot) ? ($"has the link {details[0]}", $"Give it one detail that reads {shown} instead; links belong to the thing its table's rows are.")
            : !string.Equals(OntologyNames.ColumnOf(details[0], slot), column, StringComparison.OrdinalIgnoreCase)
                ? ($"its detail {details[0]} reads {SafetyRule.Short(OntologyNames.ColumnOf(details[0], slot))}", $"Set {details[0]}'s neurail.column to {shown}.")
            : slot.Identifier != true ? ($"its detail {details[0]} isn't the identifier", $"Set identifier: true on {details[0]}.")
            : (null, null);
        if (problem is not null)
        {
            issues.Add(ValidationIssue.Error(
                IssueCodes.OntologyValuesOfShape,
                column is null ? $"{name} is made from a column, but {problem}." : $"{name} is made from the column {shown}, but {problem}.",
                advice!).AtPath($"classes.{name}.annotations.{OntologyAnnotations.ValuesOf}"));
        }
    }

    // Within one thing a word means one detail or link: an alias isn't another's name, nor another's alias.
    private static void SlotAliases(OntologyDocument document, string name, HashSet<string> reported, List<ValidationIssue> issues)
    {
        var slots = document.SlotNamesOf(name);
        var owners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var slot in slots)
        {
            owners.TryAdd(slot, slot);
        }

        foreach (var slotName in slots)
        {
            var aliases = document.SlotOf(name, slotName)?.Aliases ?? [];
            var path = document.Classes[name].SlotUsage.Find(slotName)?.Aliases.Count > 0 ? $"classes.{name}.slot_usage.{slotName}" : $"slots.{slotName}";
            for (var i = 0; i < aliases.Count; i++)
            {
                if (!owners.TryGetValue(aliases[i], out var owner))
                {
                    owners[aliases[i]] = slotName;
                }
                else if (owner != slotName && reported.Add($"{path}.aliases[{i}]"))
                {
                    issues.Add(ValidationIssue.Error(
                        IssueCodes.OntologyAliasReused,
                        string.Equals(owner, aliases[i], StringComparison.OrdinalIgnoreCase)
                            ? $"{slotName}'s alias {SafetyRule.Short(aliases[i])} is the name of another detail or link of {name}."
                            : $"The alias {SafetyRule.Short(aliases[i])} belongs to both {owner} and {slotName} of {name}.",
                        "Give each word to one detail or link of a thing.").AtPath($"{path}.aliases[{i}]"));
                }
            }
        }
    }

    // A link is matched on its column against the target's identifier: a number never equals text. A file's name is text that
    // may be a number, so a link into a folder can join either.
    private static void Joins(OntologyDocument document, OntologyValidationContext context, string name, OntologyClass thing, List<ValidationIssue> issues)
    {
        var slots = document.SlotNamesOf(name);
        foreach (var slotName in slots)
        {
            if (document.SlotOf(name, slotName) is not { Range: { } target } link || !document.IsLink(link) || link.Annotation(OntologyAnnotations.Column) is not { } column
                || StoreFolder.IsFolder(document.HomeOf(target)?.Table))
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
            .Where(each => each.Slot is not null && !document.IsLink(each.Slot) && string.Equals(OntologyNames.ColumnOf(each.Name, each.Slot), column, StringComparison.OrdinalIgnoreCase))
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
