using System.Text;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.Widgets.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Stores;

/// <summary>
/// Adds text as a new file to a document store that reads and adds (R1.40, DEC-043), through
/// <see cref="IDocumentStores"/>. It never overwrites: when the file exists it adds a number to the name, or stops
/// (<see cref="StoreFileSaver"/>).
/// </summary>
[Widget("flowchemy.save-to-store", "Save to Store", "Outputs", Icon = "SaveAlt",
    Description = "Adds the text it receives as a new file to a document store that reads and adds. It never overwrites a file.")]
public sealed class SaveToStoreWidget : WidgetBase
{
    /// <summary>The most numbered names tried when the file exists and the widget adds a number.</summary>
    public const int MaxNumberedNames = StoreFileSaver.MaxNumberedNames;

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
        context.Set(SavedPath, await StoreFileSaver.SaveAsync(stores, store, path, IfExists, bytes, cancellationToken));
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
