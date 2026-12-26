using System.Text;
using NeuRail.Core.Data;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Runs;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.Widgets.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Stores;

/// <summary>
/// Adds text, or files other widgets made, to a document store that reads and adds (R1.40, DEC-043, DEC-099), through
/// <see cref="IDocumentStores"/>. Linked files are read from the workspace and saved by family, each family under one free
/// name. It never overwrites: when a name is taken it adds a number, or stops (<see cref="StoreFileSaver"/>). A file goes
/// only to a store labelled at least as high as the file (FCH5015).
/// </summary>
[Widget("flowchemy.save-to-store", "Save to Store", WidgetCategories.Shape, PublishesResult = true, Icon = "SaveAlt", Keywords = "save, deliver, file, write, document store",
    Description = "Adds text, or the files other widgets made, as new files to a document store that reads and adds. It never overwrites a file.")]
public sealed class SaveToStoreWidget : WidgetBase
{
    /// <summary>The widget's type id.</summary>
    public const string TypeId = "flowchemy.save-to-store";

    /// <summary>The most files one step saves.</summary>
    public const int MaxFiles = 50;

    /// <summary>The largest file it reads from the workspace, in bytes (the artifact cap's default).</summary>
    public const long MaxFileBytes = 256L * 1024 * 1024;

    /// <summary>The text to save, written as UTF-8.</summary>
    [Input("Text", Required = false)]
    public Input<string> Text { get; } = new();

    /// <summary>Files other widgets made, such as Presentation's deck and handout, saved by family.</summary>
    [Input("Files", Required = false, Multiple = true, Description = "Files other widgets made, such as a deck, a video or a document; files of one family share a name.")]
    public Input<FileLink> Files { get; } = new();

    /// <summary>The first added file's path inside the store.</summary>
    [Output("Path", Description = "The path of the (first) file that was added, inside the store.")]
    public Output<string> SavedPath { get; } = new();

    /// <summary>The document store, as <c>$store:Name</c>.</summary>
    [Property("Store", Required = true, Editor = Editors.Store, Placeholder = "e.g. $store:Reports")]
    public string Store { get; set; } = string.Empty;

    /// <summary>For text, the new file's path; for files, the folder they go in, or a path naming the first file.</summary>
    [Property("Path", Editor = Editors.Path, Placeholder = "e.g. summaries/summary.md, or Decks/",
        Description = "For text: the new file's path. For files: the folder they go in (empty: the store's top), or a path ending in the first file's extension to rename its family.")]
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
        var text = context.Get(Text);
        var files = context.GetAll(Files).Where(file => file is not null).ToList();
        var path = StoreField.Normalize(Path);
        if (text is not null && files.Count > 0)
        {
            throw new WidgetException("Save to Store got both text and files.", "Use one Save to Store for the text and another for the files.");
        }

        if (files.Count == 0)
        {
            if (context.Run.Mode == RunMode.PlanPreview && text is null)
            {
                context.Publish(string.Empty, "Plan preview: nothing to save");
                return;
            }

            if (text is null)
            {
                throw new WidgetException("Save to Store got nothing to save.", "Link text, or files such as a deck or a document.");
            }

            if (path.Length == 0)
            {
                throw new WidgetException("Save to Store needs a Path for the text.", "Set Path to the new file's path inside the store, such as summaries/summary.md.");
            }

            var bytes = Encoding.UTF8.GetBytes(text);
            context.Set(SavedPath, await StoreFileSaver.SaveAsync(stores, store, path, IfExists, bytes, context.Run.Mode, cancellationToken));
            return;
        }

        if (files.Count > MaxFiles)
        {
            throw new WidgetException($"Save to Store saves at most {MaxFiles} files at once; {files.Count} are linked.", "Use more than one Save to Store.");
        }

        await CheckLabelsAsync(context, stores, store, files, cancellationToken);
        var saved = new List<string>();
        var families = files.GroupBy(file => file.Family, StringComparer.Ordinal).ToList();
        foreach (var family in families)
        {
            var members = family.DistinctBy(file => file.Id).ToList();
            var stem = Stem(path, family.Key, members[0], rename: families.Count == 1);
            var contents = new List<(string Extension, byte[] Content)>(members.Count);
            foreach (var file in members)
            {
                contents.Add((Extension(file, family.Key), await ReadAsync(context, file, cancellationToken)));
            }

            saved.AddRange(await StoreFileSaver.SaveFamilyAsync(stores, store, stem, contents, IfExists, context.Run.Mode, cancellationToken));
        }

        context.Set(SavedPath, saved[0]);
        context.Publish(string.Join("\n", saved), string.Join(", ", saved));
    }

    // FCH5015: every file's label is at most the store's; a store whose label is unknown counts as Public.
    private static async Task CheckLabelsAsync(IWidgetContext context, IDocumentStores stores, string store, List<FileLink> files, CancellationToken cancellationToken)
    {
        if (files.Select(file => file.Sensitivity).Max() is not { } highest || highest == Sensitivity.Public)
        {
            return;
        }

        var label = await stores.SensitivityAsync(store, cancellationToken) ?? Sensitivity.Public;
        if (highest > label)
        {
            var file = files.First(candidate => candidate.Sensitivity == highest);
            var message = $"\"{file.Name}\" is {Name(highest)}, so it can't go into \"{store}\", which is labelled {Name(label)}.";
            const string recommendation = "Choose a store labelled at least as high as the file, or relabel the store if its content may be that sensitive.";
            context.ReportIssue(ValidationIssue.Error(IssueCodes.FileAboveStoreLabel, message, recommendation));
            throw new WidgetException(message, recommendation) { Code = IssueCodes.FileAboveStoreLabel };
        }
    }

    // The file's bytes from the workspace; one that is gone or from elsewhere is FCH6010.
    private static async Task<byte[]> ReadAsync(IWidgetContext context, FileLink file, CancellationToken cancellationToken)
    {
        if (file.Size > MaxFileBytes)
        {
            throw new WidgetException($"\"{file.Name}\" is larger than {MaxFileBytes / (1024 * 1024)} MB.", "Make a smaller file.");
        }

        try
        {
            return await BoundedRead.ReadKeptAsync(context.Artifacts, file.Artifact, MaxFileBytes, cancellationToken)
                ?? throw new FileNotFoundException();
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException)
        {
            var message = $"The file \"{file.Name}\" isn't in this project's workspace any more, or wasn't made in this workflow.";
            const string recommendation = "Run the widget that makes it again, in this workflow.";
            context.ReportIssue(ValidationIssue.Error(IssueCodes.FileLinkBroken, message, recommendation));
            throw new WidgetException(message, recommendation) { Code = IssueCodes.FileLinkBroken };
        }
    }

    // The family's path in the store: Path as a folder, or (for one family) Path ending in the first file's extension renames it.
    internal static string Stem(string path, string family, FileLink first, bool rename)
    {
        var extension = Extension(first, family);
        if (rename && path.Length > 0 && extension.Length > 0 && path.EndsWith(extension, StringComparison.OrdinalIgnoreCase) && path.Length > extension.Length && path[^(extension.Length + 1)] != '/')
        {
            return path[..^extension.Length];
        }

        var folder = path.TrimEnd('/');
        return folder.Length == 0 ? family : folder + "/" + family;
    }

    // What a file adds to its family's name: steering-q3.handout.pdf in family steering-q3 adds .handout.pdf.
    internal static string Extension(FileLink file, string family) =>
        file.Name.StartsWith(family + ".", StringComparison.Ordinal) ? file.Name[family.Length..]
        : file.Name.LastIndexOf('.') is var dot and > 0 ? file.Name[dot..] : string.Empty;

    private static string Name(Sensitivity label) => label switch
    {
        Sensitivity.Confidential => "Confidential",
        Sensitivity.Internal => "Internal",
        _ => "Public",
    };
}

/// <summary>What Save to Store does when the file exists: it never overwrites.</summary>
public enum ExistingFile
{
    /// <summary>Adds " (2)", " (3)" … to the name.</summary>
    AddNumber,

    /// <summary>Stops with an error.</summary>
    Stop,
}
