using System.Text;
using Flowchemy.Core.Services;
using Flowchemy.Core.Validation;
using Flowchemy.Core.Widgets;
using Flowchemy.Widgets.Loaders;
using Microsoft.Extensions.DependencyInjection;

namespace Flowchemy.Widgets.Stores;

/// <summary>
/// Adds text as a new file to a document store that reads and adds (R1.40, DEC-043), through
/// <see cref="IDocumentStores"/>. It never overwrites: when the file exists it adds a number to the name, or stops.
/// </summary>
[Widget("flowchemy.save-to-store", "Save to Store", "Outputs", Icon = "SaveAlt",
    Description = "Adds the text it receives as a new file to a document store that reads and adds. It never overwrites a file.")]
public sealed class SaveToStoreWidget : WidgetBase
{
    /// <summary>The most numbered names tried when the file exists and the widget adds a number.</summary>
    public const int MaxNumberedNames = 100;

    /// <summary>The text to save, written as UTF-8.</summary>
    [Input("Text")]
    public Input<string> Text { get; } = new();

    /// <summary>The added file's path inside the store.</summary>
    [Output("Path", Description = "The path of the file that was added, inside the store.")]
    public Output<string> SavedPath { get; } = new();

    /// <summary>The document store, as <c>$store:Name</c>.</summary>
    [Property("Store", Required = true, Editor = Editors.Store, Placeholder = "e.g. $store:Reports")]
    public string Store { get; set; } = string.Empty;

    /// <summary>The new file's path inside <see cref="Store"/>.</summary>
    [Property("Path", Required = true, Editor = Editors.Path, Placeholder = "e.g. summaries/summary.md",
        Description = "The new file's path inside the store; its type must be one the store offers.")]
    public string Path { get; set; } = string.Empty;

    /// <summary>What to do when the file exists.</summary>
    [Property("If the file exists", Description = "A file is never overwritten: add a number to the name, or stop with an error.")]
    public ExistingFile IfExists { get; set; } = ExistingFile.AddNumber;

    /// <inheritdoc />
    public override IEnumerable<ValidationIssue> Validate()
    {
        if (StoreField.Check(Store, "store") is { } issue)
        {
            yield return issue;
        }
    }

    /// <inheritdoc />
    protected override async Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        var store = StoreField.NameOf(Store)!;
        var stores = context.Services.GetRequiredService<IDocumentStores>();
        var bytes = Encoding.UTF8.GetBytes(context.Get(Text) ?? string.Empty);
        var path = StoreField.Normalize(Path);
        var taken = await TakenNamesAsync(stores, store, path, cancellationToken);
        var chosen = Candidates(path).Take(IfExists == ExistingFile.AddNumber ? MaxNumberedNames : 1).FirstOrDefault(candidate => !taken.Contains(candidate))
            ?? throw new WidgetException(
                $"\"{path}\" already exists in \"{store}\".",
                IfExists == ExistingFile.AddNumber ? "Choose another file name." : "Choose another file name, or set \"If the file exists\" to add a number.");
        using var content = new MemoryStream(bytes, writable: false);
        await stores.AddAsync(store, chosen, content, cancellationToken);
        context.Set(SavedPath, chosen);
    }

    // The names already in the target folder; folders the store doesn't list count as empty.
    private static async Task<HashSet<string>> TakenNamesAsync(IDocumentStores stores, string store, string path, CancellationToken cancellationToken)
    {
        var folder = path.Contains('/', StringComparison.Ordinal) ? path[..path.LastIndexOf('/')] : string.Empty;
        try
        {
            return [.. (await stores.ListAsync(store, folder, cancellationToken)).Select(item => item.Path)];
        }
        catch (WidgetException) when (folder.Length > 0)
        {
            return [];
        }
    }

    // "a/b.md", then "a/b (2).md", "a/b (3).md" …
    internal static IEnumerable<string> Candidates(string path)
    {
        yield return path;
        var slash = path.LastIndexOf('/');
        var name = path[(slash + 1)..];
        var dot = name.LastIndexOf('.');
        var (stem, extension) = dot > 0 ? (name[..dot], name[dot..]) : (name, string.Empty);
        for (var number = 2; ; number++)
        {
            yield return $"{path[..(slash + 1)]}{stem} ({number}){extension}";
        }
    }
}

/// <summary>What Save to Store does when the file exists: it never overwrites.</summary>
public enum ExistingFile
{
    /// <summary>Adds " (2)", " (3)" … to the name.</summary>
    AddNumber,

    /// <summary>Stops with an error.</summary>
    Stop,
}
