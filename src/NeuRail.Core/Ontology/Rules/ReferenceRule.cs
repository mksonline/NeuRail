using NeuRail.Core.Data;
using NeuRail.Core.References;
using NeuRail.Core.Validation;

namespace NeuRail.Core.Ontology.Rules;

/// <summary>
/// Layer 2 (FCH71xx): every name the document uses exists: ranges, slots, <c>is_a</c>, imports, sources, tables and
/// columns; no two names clash; a link points to a class it can match on.
/// </summary>
internal sealed class ReferenceRule : IOntologyRule
{
    public IEnumerable<ValidationIssue> Check(OntologyDocument document, OntologyValidationContext context)
    {
        var issues = new List<ValidationIssue>();
        var symbols = OntologySymbols.Collect(document, context, issues);
        if (document.DefaultRange is { } defaultRange && !symbols.IsRange(defaultRange))
        {
            issues.Add(UndefinedRange("default_range", defaultRange, symbols));
        }

        foreach (var (name, slot) in document.Slots)
        {
            if (slot.Range is { } range && !symbols.IsRange(range))
            {
                issues.Add(UndefinedRange($"slots.{name}.range", range, symbols));
            }
        }

        foreach (var (name, slot) in document.Slots)
        {
            Repeated(slot.Aliases, $"slots.{name}.aliases", "alias", issues);
        }

        foreach (var (name, type) in document.Types)
        {
            if (type.TypeOf is { } typeOf && !OntologySymbols.BuiltInTypes.Contains(typeOf))
            {
                issues.Add(ValidationIssue.Error(
                    IssueCodes.OntologyUndefinedRange,
                    $"The type {name} narrows {typeOf}, which isn't one of LinkML's built-in types.",
                    $"Use a built-in type{Hint(typeOf, OntologySymbols.BuiltInTypes)}, such as string or integer.").AtPath($"types.{name}.typeof"));
            }
        }

        foreach (var (name, thing) in document.Classes)
        {
            Class(document, symbols, name, thing, issues);
        }

        Clashes(document, issues);
        Links(document, issues);
        Sources(document, context, issues);
        return issues;
    }

    private static void Class(OntologyDocument document, OntologySymbols symbols, string name, OntologyClass thing, List<ValidationIssue> issues)
    {
        var path = $"classes.{name}";
        if (thing.IsA is { } parent && !symbols.Classes.Contains(parent))
        {
            issues.Add(ValidationIssue.Error(
                IssueCodes.OntologyUndefinedClass,
                $"{name} is a kind of {parent}, but there is no class {parent}.",
                $"Name an existing class{Hint(parent, symbols.Classes)}, or add {parent} under classes.").AtPath($"{path}.is_a"));
        }

        Repeated(thing.Slots, $"{path}.slots", "slot", issues);
        Repeated(thing.Aliases, $"{path}.aliases", "alias", issues);
        if (thing.Annotations.ContainsKey(OntologyAnnotations.ValuesOf) && document.HomeOf(name) is null)
        {
            issues.Add(ValidationIssue.Error(
                IssueCodes.OntologyValuesOfWithoutTable,
                $"{name} is made from a column, but doesn't say of which table.",
                $"Give {name} the neurail.source and neurail.table of the thing whose column it is.").AtPath($"{path}.annotations.{OntologyAnnotations.ValuesOf}"));
        }

        for (var i = 0; i < thing.Slots.Count; i++)
        {
            if (!symbols.Slots.Contains(thing.Slots[i]))
            {
                issues.Add(ValidationIssue.Error(
                    IssueCodes.OntologyUndefinedSlot,
                    $"{name} lists the slot {thing.Slots[i]}, which isn't defined under slots.",
                    $"Add {thing.Slots[i]} under slots{Hint(thing.Slots[i], symbols.Slots)}.").AtPath($"{path}.slots[{i}]"));
            }
        }

        var own = document.SlotNamesOf(name);
        foreach (var (slotName, usage) in thing.SlotUsage)
        {
            if (!own.Contains(slotName, StringComparer.Ordinal))
            {
                issues.Add(ValidationIssue.Warning(
                    IssueCodes.OntologyUsageWithoutSlot,
                    $"{name} narrows the slot {slotName} in slot_usage, but doesn't have it.",
                    $"Add {slotName} to {name}'s slots, or remove it from slot_usage.").AtPath($"{path}.slot_usage.{slotName}"));
            }

            Repeated(usage.Aliases, $"{path}.slot_usage.{slotName}.aliases", "alias", issues);
            if (usage.Range is { } range && !symbols.IsRange(range))
            {
                issues.Add(UndefinedRange($"{path}.slot_usage.{slotName}.range", range, symbols));
            }
        }
    }

    private static void Repeated(IReadOnlyList<string> items, string path, string what, List<ValidationIssue> issues)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < items.Count; i++)
        {
            if (!seen.Add(items[i]))
            {
                issues.Add(ValidationIssue.Warning(IssueCodes.OntologyRepeatedItem, $"The {what} {items[i]} is listed twice.", "Remove the second one.").AtPath($"{path}[{i}]"));
            }
        }
    }

    // A range must find one thing: a class, a type and an enum can't share a name, and names can't differ only in case.
    private static void Clashes(OntologyDocument document, List<ValidationIssue> issues)
    {
        var owners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void Claim(IEnumerable<string> names, string section)
        {
            foreach (var name in names)
            {
                if (owners.TryGetValue(name, out var other))
                {
                    issues.Add(ValidationIssue.Error(
                        IssueCodes.OntologyDuplicateName,
                        other == section
                            ? $"{section} has two names that differ only in case: {name}."
                            : $"{name} is both a {Singular(other)} and a {Singular(section)}, so a range naming it is ambiguous.",
                        "Rename one of them.").AtPath($"{section}.{name}"));
                }
                else
                {
                    owners[name] = section;
                }
            }
        }

        Claim(document.Classes.Keys, "classes");
        Claim(document.Types.Keys, "types");
        Claim(document.Enums.Keys, "enums");
        owners.Clear();
        Claim(document.Slots.Keys, "slots");
    }

    private static string Singular(string section) => section[..^(section == "classes" ? 2 : 1)];

    // A link is matched on its target's identifier, so a target without one can't be matched.
    private static void Links(OntologyDocument document, List<ValidationIssue> issues)
    {
        var reported = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (name, _) in document.Classes)
        {
            foreach (var slotName in document.SlotNamesOf(name))
            {
                if (document.SlotOf(name, slotName) is not { Range: { } target } slot || !document.IsLink(slot) || HasIdentifier(document, target) || !reported.Add(slotName))
                {
                    continue;
                }

                issues.Add(ValidationIssue.Warning(
                    IssueCodes.OntologyLinkWithoutIdentifier,
                    $"The link {slotName} points to {target}, which has no identifier to match on.",
                    $"Mark the detail that identifies one {target} with identifier: true.").AtPath(document.Slots.ContainsKey(slotName) ? $"slots.{slotName}.range" : $"classes.{name}.slot_usage.{slotName}.range"));
            }
        }
    }

    internal static bool HasIdentifier(OntologyDocument document, string className) =>
        document.IdentifierOf(className) is not null;

    private static void Sources(OntologyDocument document, OntologyValidationContext context, List<ValidationIssue> issues)
    {
        foreach (var (name, thing) in document.Classes)
        {
            if (thing.Annotation(OntologyAnnotations.Source) is not { } source)
            {
                continue;
            }

            var path = $"classes.{name}.annotations.{OntologyAnnotations.Source}";
            if (context.Sources is { } sources && !sources.Contains(source, StringComparer.OrdinalIgnoreCase))
            {
                issues.Add(ValidationIssue.Warning(
                    IssueCodes.OntologyUnknownSource,
                    $"{name} lives in {source}, but this workspace has no database credential or document store by that name.",
                    "Pick a source that exists, or add it first.").AtPath(path));
                continue;
            }

            if (context.Suggested is not { } suggested)
            {
                continue;
            }

            var found = suggested.Classes.Values.Where(each => string.Equals(each.Annotation(OntologyAnnotations.Source), source, StringComparison.OrdinalIgnoreCase)).ToList();
            if (found.Count == 0 || thing.Annotation(OntologyAnnotations.Table) is not { } table)
            {
                continue;
            }

            var match = found.Where(each => string.Equals(each.Annotation(OntologyAnnotations.Table), table, StringComparison.OrdinalIgnoreCase)).ToList();
            if (match.Count == 0 && found.Exists(each => IsEarlierCard(each, source, table)))
            {
                continue;
            }

            if (match.Count == 0)
            {
                issues.Add(ValidationIssue.Warning(
                    IssueCodes.OntologyUnknownColumn,
                    $"{name} lives in the table {table}, which NeuRail didn't find in {source}.",
                    $"Pick a table NeuRail found{Hint(table, found.Select(each => each.Annotation(OntologyAnnotations.Table)!).Where(each => each is not null))}, or refresh the suggestions.")
                    .AtPath($"classes.{name}.annotations.{OntologyAnnotations.Table}"));
                continue;
            }

            var columns = Columns(suggested, suggested.Classes.First(each => match.Contains(each.Value)).Key);
            foreach (var slotName in thing.Slots)
            {
                if (document.SlotOf(name, slotName) is not { } slot || document.IsLink(slot) && slot.Annotation(OntologyAnnotations.Column) is null)
                {
                    continue;
                }

                var column = OntologyNames.ColumnOf(slotName, slot);
                if (!columns.Contains(column))
                {
                    issues.Add(ValidationIssue.Warning(
                        IssueCodes.OntologyUnknownColumn,
                        $"{name}'s detail {slotName} reads the column {column}, which NeuRail didn't find in {table}.",
                        $"Set neurail.column to a column of {table}{Hint(column, columns)}.")
                        .AtPath(slot.Annotation(OntologyAnnotations.Column) is null ? $"classes.{name}.slots[{IndexOf(thing.Slots, slotName)}]" : ColumnPath(document, name, slotName)));
                }
            }
        }
    }

    // Before a folder could be read (M21), its card was named after it with no slash, or after its store, and a person wrote
    // its details: the folder NeuRail finds now is the same place, and says nothing of those details.
    private static bool IsEarlierCard(OntologyClass found, string source, string table)
    {
        if (found.Annotation(OntologyAnnotations.Table) is not { } folder || !StoreFolder.IsFolder(folder) || StoreFolder.IsFolder(table))
        {
            return false;
        }

        var name = folder == "/" ? ReferenceSyntax.Store.ReferencedNames(source).FirstOrDefault() : folder.Trim('/').Split('/')[^1];
        return string.Equals(name, table, StringComparison.OrdinalIgnoreCase) || string.Equals(folder.Trim('/'), table.Trim('/'), StringComparison.OrdinalIgnoreCase);
    }

    private static int IndexOf(IReadOnlyList<string> items, string item)
    {
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i] == item)
            {
                return i;
            }
        }

        return 0;
    }

    private static string ColumnPath(OntologyDocument document, string className, string slotName) =>
        document.Classes[className].SlotUsage.Find(slotName)?.Annotation(OntologyAnnotations.Column) is not null
            ? $"classes.{className}.slot_usage.{slotName}.annotations.{OntologyAnnotations.Column}"
            : $"slots.{slotName}.annotations.{OntologyAnnotations.Column}";

    /// <summary>The columns a class of the suggested baseline reads: each slot's column, or its name.</summary>
    internal static HashSet<string> Columns(OntologyDocument document, string className) =>
        new(document.SlotNamesOf(className).Select(slot => document.SlotOf(className, slot)?.Annotation(OntologyAnnotations.Column) ?? slot), StringComparer.OrdinalIgnoreCase);

    private static ValidationIssue UndefinedRange(string path, string range, OntologySymbols symbols) =>
        ValidationIssue.Error(
            IssueCodes.OntologyUndefinedRange,
            $"The range {range} isn't a class, a type or an enum.",
            $"Name a class, an enum or a type{Hint(range, symbols.Ranges)}, such as string, integer or date.").AtPath(path);

    private static string Hint(string value, IEnumerable<string> candidates) =>
        Suggestions.Closest(value, candidates) is { } closest ? $" (did you mean {closest}?)" : string.Empty;
}
