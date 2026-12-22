using NeuRail.Core.Data;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.Widgets.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Loaders;

/// <summary>
/// A document store, a folder or file in it, and a file-type filter (R2.3). Its Knowledge output is what Chat searches,
/// through the store's search index; its Documents output loads the files themselves, as Document Loader does.
/// </summary>
[Widget("flowchemy.data-source", "Data Source", "Loaders", Icon = "Storage", Keywords = "files, documents, knowledge, store, rag, search",
    Description = "A document store's files: as documents, and as knowledge that Chat searches.")]
public sealed class DataSourceWidget : WidgetBase
{
    /// <summary>The longest file-type filter.</summary>
    public const int MaxFileTypes = 20;

    /// <summary>The files, one document each: a file, or a folder's files (not its subfolders) that pass the filter.</summary>
    [Output("Documents", Description = "The files' text, one document per file. Loads every file on each run, but only when this output is linked.")]
    public Output<IReadOnlyList<Document>> Documents { get; } = new();

    /// <summary>What to search: the store's index, narrowed to the folder (with its subfolders) and the filter.</summary>
    [Output("Knowledge", Description = "Link it to Chat: it searches the store's search index.")]
    public Output<Knowledge> Knowledge { get; } = new();

    /// <summary>The document store, as <c>$store:Name</c>.</summary>
    [Property("Store", Required = true, Editor = Editors.Store, Placeholder = "e.g. $store:Contracts")]
    public string? Store { get; set; }

    /// <summary>A folder or file inside <see cref="Store"/>; empty for all of it.</summary>
    [Property("Path", Editor = Editors.Path, Placeholder = "e.g. 2026, or a file",
        Description = "A folder or file inside the store; empty for all of it.")]
    public string? Path { get; set; }

    /// <summary>File types to keep, such as <c>.pdf, .pptx</c>; empty for all the store offers.</summary>
    [Property("File types", Placeholder = "e.g. .pdf, .pptx", Description = "Only files of these types; empty for every type the store offers.")]
    public string? FileTypes { get; set; }

    /// <summary>
    /// The workspace ontology that describes this store's documents, as <c>$onto:Name</c> (R2.21); empty for none. A Data
    /// Map linked to this widget drafts the store's things into it.
    /// </summary>
    [Property("Ontology", Group = PropertyGroup.Advanced, Editor = Editors.Ontology, Placeholder = "e.g. $onto:Sales",
        Description = "Optional. The ontology that describes these documents: what they are about and how they connect to your other data.")]
    public string? Ontology { get; set; }

    /// <inheritdoc />
    public override IEnumerable<ValidationIssue> Validate()
    {
        if (OntologyField.Check(Ontology, "ontology") is { } ontologyIssue)
        {
            yield return ontologyIssue;
        }

        if (StoreField.Check(Store, "store") is { } issue)
        {
            yield return issue;
        }

        var types = Types(FileTypes);
        if (types.Count > MaxFileTypes || types.Any(type => type.Length < 2 || type.Length > 16 || !type[1..].All(char.IsLetterOrDigit)))
        {
            yield return ValidationIssue.Error(
                    IssueCodes.InvalidPropertyValue,
                    "Write file types as extensions separated by commas, such as .pdf, .pptx.",
                    $"Use at most {MaxFileTypes} types of letters and digits, each with its dot.")
                .AtPath("fileTypes");
        }
    }

    /// <inheritdoc />
    protected override async Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        var store = StoreField.NameOf(Store)!;
        var path = StoreField.Normalize(Path);
        var knowledge = new Knowledge(store, path, Types(FileTypes));
        context.Set(Knowledge, knowledge);
        if (!context.IsLinked(Documents))
        {
            // Only Knowledge is linked, as for Chat: the index has the files, so don't read them all again.
            return;
        }

        context.Set(Documents, await StoreDocuments.LoadAsync(
            context.Services.GetRequiredService<IDocumentStores>(),
            context.Services.GetRequiredService<DocumentParserRegistry>(),
            context.Artifacts,
            store,
            path,
            file => knowledge.FileTypes.Count == 0 || knowledge.Covers(file),
            cancellationToken));
    }

    // ".PDF, pptx" → [".pdf", ".pptx"]
    private static List<string> Types(string? text) =>
        [.. (text ?? string.Empty).Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(type => (type.StartsWith('.') ? type : "." + type).ToLowerInvariant())
            .Distinct(StringComparer.Ordinal)];
}
