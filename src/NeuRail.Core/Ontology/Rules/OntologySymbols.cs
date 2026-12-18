using NeuRail.Core.References;
using NeuRail.Core.Validation;

namespace NeuRail.Core.Ontology.Rules;

/// <summary>The names a document can refer to: its own and those of its imports, followed up to the import depth.</summary>
internal sealed class OntologySymbols
{
    /// <summary>The import that brings LinkML's built-in types.</summary>
    public const string LinkmlTypes = "linkml:types";

    /// <summary>LinkML's built-in types (<c>linkml:types</c>).</summary>
    public static readonly HashSet<string> BuiltInTypes = new(StringComparer.Ordinal)
    {
        "string", "integer", "boolean", "float", "double", "decimal", "time", "date", "datetime", "date_or_datetime",
        "uriorcurie", "curie", "uri", "ncname", "objectidentifier", "nodeidentifier", "jsonpointer", "jsonpath", "sparqlpath",
    };

    /// <summary>The built-in types that hold numbers.</summary>
    public static readonly HashSet<string> NumberTypes = new(StringComparer.Ordinal) { "integer", "float", "double", "decimal" };

    /// <summary>The built-in types that hold text.</summary>
    public static readonly HashSet<string> TextTypes = new(StringComparer.Ordinal) { "string", "uri", "uriorcurie", "curie", "ncname" };

    public HashSet<string> Classes { get; } = new(StringComparer.Ordinal);

    public HashSet<string> Slots { get; } = new(StringComparer.Ordinal);

    public HashSet<string> Types { get; } = new(StringComparer.Ordinal);

    public HashSet<string> Enums { get; } = new(StringComparer.Ordinal);

    /// <summary>Every name a range may use.</summary>
    public IEnumerable<string> Ranges => Classes.Concat(Types).Concat(Enums).Concat(BuiltInTypes);

    public bool IsRange(string name) => Classes.Contains(name) || Types.Contains(name) || Enums.Contains(name) || BuiltInTypes.Contains(name);

    /// <summary>Collects a document's names and its imports' names, reporting imports that can't be followed.</summary>
    public static OntologySymbols Collect(OntologyDocument document, OntologyValidationContext context, List<ValidationIssue> issues)
    {
        var symbols = new OntologySymbols();
        symbols.Add(document);
        var stack = new List<string>();
        if (document.Name is { } own)
        {
            stack.Add(own);
        }

        symbols.Follow(document, context, stack, issues, report: true);
        return symbols;
    }

    private void Add(OntologyDocument document)
    {
        Classes.UnionWith(document.Classes.Keys);
        Slots.UnionWith(document.Slots.Keys);
        Types.UnionWith(document.Types.Keys);
        Enums.UnionWith(document.Enums.Keys);
    }

    private void Follow(OntologyDocument document, OntologyValidationContext context, List<string> stack, List<ValidationIssue> issues, bool report)
    {
        for (var i = 0; i < document.Imports.Count; i++)
        {
            var name = document.Imports[i];
            var path = $"imports[{i}]";
            if (name == LinkmlTypes)
            {
                continue;
            }

            if (stack.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                if (report)
                {
                    issues.Add(ValidationIssue.Error(
                        IssueCodes.OntologyImportCycle,
                        $"Importing {name} leads back to {string.Join(" → ", stack)}: the imports form a cycle.",
                        "Remove one of the imports in the cycle.").AtPath(path));
                }

                continue;
            }

            if (!ReferenceNames.IsValid(name))
            {
                if (report)
                {
                    issues.Add(ValidationIssue.Error(
                        IssueCodes.OntologyUndefinedImport,
                        $"\"{name}\" can't be imported: write linkml:types or the name of a workspace ontology.",
                        ReferenceNames.Rule).AtPath(path));
                }

                continue;
            }

            if (context.ResolveImport is null)
            {
                continue;
            }

            if (context.ResolveImport(name) is not { } imported)
            {
                if (report)
                {
                    issues.Add(ValidationIssue.Error(
                        IssueCodes.OntologyUndefinedImport,
                        $"This workspace has no ontology named \"{name}\" to import.",
                        "Create it on the Ontologies page, or remove the import.").AtPath(path));
                }

                continue;
            }

            if (stack.Count >= OntologyLimits.MaxImportDepth)
            {
                if (report)
                {
                    issues.Add(ValidationIssue.Error(
                        IssueCodes.OntologyTooLarge,
                        $"Importing {name} reaches deeper than {OntologyLimits.MaxImportDepth} levels of imports.",
                        "Import fewer levels: merge some ontologies.").AtPath(path));
                }

                continue;
            }

            Add(imported);
            stack.Add(name);

            // Problems inside an imported ontology are that ontology's own; only cycles back here and depth count.
            FollowNested(imported, context, stack, issues, path);
            stack.RemoveAt(stack.Count - 1);
        }
    }

    private void FollowNested(OntologyDocument document, OntologyValidationContext context, List<string> stack, List<ValidationIssue> issues, string path)
    {
        var nested = new List<ValidationIssue>();
        Follow(document, context, stack, nested, report: true);
        issues.AddRange(nested.Where(issue => issue.Code is IssueCodes.OntologyImportCycle or IssueCodes.OntologyTooLarge).Select(issue => issue.AtPath(path)).Take(1));
    }
}
