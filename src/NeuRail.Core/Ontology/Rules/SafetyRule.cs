using System.Text.RegularExpressions;
using NeuRail.Core.Ontology.Serialization;
using NeuRail.Core.Security;
using NeuRail.Core.Validation;

namespace NeuRail.Core.Ontology.Rules;

/// <summary>
/// What every document must be, whatever it describes: names that can be shown and written back, annotation values
/// NeuRail knows, patterns that compile, and no connection string, credential or secret anywhere (FCH7109).
/// </summary>
internal sealed class SafetyRule : IOntologyRule
{
    private static readonly HashSet<string> Statuses = new(StringComparer.OrdinalIgnoreCase) { OntologyAnnotations.Draft, OntologyAnnotations.Confirmed };
    private static readonly HashSet<string> Sensitivities = new(StringComparer.OrdinalIgnoreCase) { "public", "internal", "confidential" };

    public IEnumerable<ValidationIssue> Check(OntologyDocument document, OntologyValidationContext context)
    {
        // What a save is refused for comes first: only so many issues are listed.
        var issues = new List<ValidationIssue>();
        if (IsTooWide(document))
        {
            issues.Add(ValidationIssue.Error(
                IssueCodes.OntologyTooLarge,
                $"The things have more than {OntologyLimits.MaxInheritedSlots:N0} details and links together, inherited ones counted for each thing.",
                "Give a thing that others inherit from fewer details, or split the ontology into several and import them.").AtPath("classes"));
        }

        Secrets(OntologyTree.From(document), string.Empty, issues);
        Names(document.Classes.Keys, "classes", issues);
        Names(document.Slots.Keys, "slots", issues);
        Names(document.Types.Keys, "types", issues);
        Names(document.Enums.Keys, "enums", issues);
        foreach (var (name, thing) in document.Classes)
        {
            Annotations(thing.Annotations, $"classes.{name}.annotations", issues);
            foreach (var (slotName, usage) in thing.SlotUsage)
            {
                Slot(usage, $"classes.{name}.slot_usage.{slotName}", issues);
            }
        }

        foreach (var (name, slot) in document.Slots)
        {
            Slot(slot, $"slots.{name}", issues);
        }

        foreach (var (name, type) in document.Types)
        {
            Pattern(type.Pattern, $"types.{name}.pattern", issues);
        }

        return issues;
    }

    /// <summary>Whether the things have more details, inherited ones included, than an ontology may (<see cref="OntologyLimits.MaxInheritedSlots"/>).</summary>
    internal static bool IsTooWide(OntologyDocument document)
    {
        var left = OntologyLimits.MaxInheritedSlots;
        return document.Classes.Keys.Any(thing => (left -= document.SlotNamesOf(thing).Count) < 0);
    }

    private static void Slot(OntologySlot slot, string path, List<ValidationIssue> issues)
    {
        Annotations(slot.Annotations, $"{path}.annotations", issues);
        Pattern(slot.Pattern, $"{path}.pattern", issues);
        if (slot.Title is { } title && (title.Trim().Length is 0 or > OntologyLimits.MaxTitleLength || !OntologyNames.IsOneLine(title.Trim())))
        {
            issues.Add(ValidationIssue.Error(
                IssueCodes.OntologyTitleInvalid,
                title.Trim().Length == 0 ? "The title is empty." : $"The title \"{Short(title.Trim())}\" is too long or isn't one line.",
                $"Write 1 to {OntologyLimits.MaxTitleLength} characters on one line, such as \"reports to\", or remove it.").AtPath($"{path}.title"));
        }

        for (var i = 0; i < slot.Aliases.Count; i++)
        {
            if (!IsValidName(slot.Aliases[i]) || !OntologyNames.IsOneLine(slot.Aliases[i]))
            {
                issues.Add(ValidationIssue.Error(
                    IssueCodes.OntologyInvalidName,
                    slot.Aliases[i].Length == 0 ? "An alias is empty." : $"The alias \"{Short(slot.Aliases[i])}\" is too long or holds control characters.",
                    $"Use 1 to {OntologyLimits.MaxNameLength} characters without line breaks or tabs.").AtPath($"{path}.aliases[{i}]"));
            }
        }
    }

    private static void Names(IEnumerable<string> names, string section, List<ValidationIssue> issues)
    {
        foreach (var name in names.Where(name => !IsValidName(name)))
        {
            issues.Add(ValidationIssue.Error(
                IssueCodes.OntologyInvalidName,
                name.Length == 0 ? $"A name under {section} is empty." : $"The name \"{Short(name)}\" under {section} is too long or holds control characters.",
                $"Use a name of 1 to {OntologyLimits.MaxNameLength} characters without line breaks or tabs.").AtPath($"{section}.{name}"));
        }
    }

    internal static bool IsValidName(string name) =>
        name.Length is > 0 and <= OntologyLimits.MaxNameLength && !name.Any(char.IsControl) && name.Trim().Length == name.Length;

    private static void Annotations(OntologyMap<OntologyValue> annotations, string path, List<ValidationIssue> issues)
    {
        Names(annotations.Keys, path, issues);
        Known(annotations, OntologyAnnotations.Status, Statuses, path, issues);
        Known(annotations, OntologyAnnotations.Sensitivity, Sensitivities, path, issues);
    }

    private static void Known(OntologyMap<OntologyValue> annotations, string key, HashSet<string> allowed, string path, List<ValidationIssue> issues)
    {
        if (annotations.Find(key) is { } value && !(value.IsScalar && allowed.Contains(value.Text!)))
        {
            issues.Add(ValidationIssue.Error(
                IssueCodes.OntologyInvalidAnnotation,
                $"{key} is \"{Short(value.ToString())}\"; it takes one of {string.Join(", ", allowed)}.",
                $"Write {string.Join(" or ", allowed)}.").AtPath($"{path}.{key}"));
        }
    }

    private static void Pattern(string? pattern, string path, List<ValidationIssue> issues)
    {
        if (pattern is null)
        {
            return;
        }

        try
        {
            _ = new Regex(pattern, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
        }
        catch (ArgumentException exception)
        {
            issues.Add(ValidationIssue.Error(
                IssueCodes.OntologyInvalidPattern,
                $"The pattern isn't a valid regular expression: {exception.Message}",
                "Fix the pattern, or remove it.").AtPath(path));
        }
    }

    // Every key and every text in the document, kept keys and nested annotations included.
    private static void Secrets(OntologyValue value, string path, List<ValidationIssue> issues)
    {
        switch (value.Kind)
        {
            case OntologyValueKind.Text when SecretText.LooksSecret(value.Text!):
                issues.Add(Secret(path));
                break;
            case OntologyValueKind.Map:
                foreach (var (key, entry) in value.Entries)
                {
                    var at = OntologyBinder.Join(path, key);
                    if (SecretText.LooksSecret(key))
                    {
                        issues.Add(Secret(at));
                    }

                    Secrets(entry, at, issues);
                }

                break;
            case OntologyValueKind.List:
                for (var i = 0; i < value.Items.Count; i++)
                {
                    Secrets(value.Items[i], $"{path}[{i}]", issues);
                }

                break;
        }
    }

    private static ValidationIssue Secret(string path) =>
        ValidationIssue.Error(
            IssueCodes.OntologySecret,
            "This looks like a connection string, a password or a secret key; an ontology never holds one.",
            "Name the source instead (its database credential or $store:Name); secrets belong in Credentials or API Keys.").AtPath(path);

    internal static string Short(string text)
    {
        var line = OntologyNames.IsOneLine(text) ? text : string.Concat(text.Select(c => OntologyNames.IsOneLine(c.ToString()) ? c : ' '));
        return line.Length <= 40 ? line : string.Concat(line.AsSpan(0, 39), "…");
    }
}
