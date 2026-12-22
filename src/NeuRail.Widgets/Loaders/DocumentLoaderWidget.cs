using NeuRail.Core.Data;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.Widgets.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Loaders;

/// <summary>
/// Loads documents with the parser registered for each file's extension (<see cref="DocumentParserRegistry"/>), so new
/// formats need no change here: a file uploaded to the project, or a file or a whole folder of a document store
/// (<c>$store:Name</c> and a path, R1.40), read through <see cref="IDocumentStores"/>.
/// </summary>
[Widget("flowchemy.document-loader", "Document Loader", "Loaders", Icon = "Description", Keywords = "file, pdf, upload, ocr, read, folder", Audience = WidgetAudience.Expert,
    Description = "Loads an uploaded file, or a file or folder of a document store, as documents.")]
[Requires("ocr", Optional = true, Purpose = "Reads the text of scanned PDF pages.",
    Alternative = "Use PDF files with a text layer; scanned pages load with a note that they need OCR.")]
public sealed class DocumentLoaderWidget : WidgetBase
{
    /// <summary>The most files one folder load reads.</summary>
    public const int MaxFolderFiles = StoreDocuments.MaxFolderFiles;

    /// <summary>The loaded documents: one for a file, one per readable file for a folder.</summary>
    [Output("Documents")]
    public Output<IReadOnlyList<Document>> Documents { get; } = new();

    /// <summary>The uploaded file to load, as the alternative to <see cref="Store"/>.</summary>
    [Property("File", Description = "A file uploaded to this project. Leave it empty to load from a document store.")]
    public FileRef File { get; set; }

    /// <summary>The document store, as <c>$store:Name</c>.</summary>
    [Property("Store", Editor = Editors.Store, Placeholder = "e.g. $store:Docs",
        Description = "A document store, as the alternative to an uploaded file.")]
    public string? Store { get; set; }

    /// <summary>The file or folder inside <see cref="Store"/>.</summary>
    [Property("Path", Editor = Editors.Path, Placeholder = "e.g. reports/q3.pdf, or a folder",
        Description = "A file or folder inside the store; empty for the store's top folder. A folder loads every file NeuRail can read.")]
    public string? Path { get; set; }

    /// <inheritdoc />
    public override IEnumerable<ValidationIssue> Validate()
    {
        var fromStore = !string.IsNullOrWhiteSpace(Store);
        if (fromStore && !File.IsEmpty)
        {
            yield return ValidationIssue.Error(
                    IssueCodes.InvalidPropertyValue, "Choose an uploaded file or a store, not both.", "Clear the file, or clear the store and its path.")
                .AtPath("file");
        }
        else if (!fromStore && File.IsEmpty)
        {
            yield return ValidationIssue.Error(
                    IssueCodes.RequiredPropertyMissing, "Choose an uploaded file, or a store.", "Pick a file, or a store and a path inside it.")
                .AtPath("file");
        }

        if (StoreField.Check(Store, "store") is { } issue)
        {
            yield return issue;
        }
    }

    /// <inheritdoc />
    protected override async Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        var parsers = context.Services.GetRequiredService<DocumentParserRegistry>();
        if (StoreField.NameOf(Store) is { } store)
        {
            context.Set(Documents, await StoreDocuments.LoadAsync(
                context.Services.GetRequiredService<IDocumentStores>(), parsers, context.Artifacts, store, StoreField.Normalize(Path), _ => true, cancellationToken));
            return;
        }

        var parser = parsers.Find(File.Name) ?? throw new WidgetException(
            $"NeuRail can't read \"{File.Name}\".", $"Upload a file of one of these types instead: {string.Join(", ", parsers.Extensions)}.");
        await using var content = await OpenAsync(context.Services.GetRequiredService<IFileStore>(), cancellationToken);
        context.Set(Documents, [await parser.ParseAsync(content, File.Name, cancellationToken)]);
    }

    private async Task<Stream> OpenAsync(IFileStore files, CancellationToken cancellationToken)
    {
        try
        {
            return await files.OpenReadAsync(File, cancellationToken);
        }
        catch (FileNotFoundException)
        {
            throw new WidgetException($"The file \"{File.Name}\" isn't in this project anymore.", "Upload it again, then pick it in the Document Loader.");
        }
    }
}
