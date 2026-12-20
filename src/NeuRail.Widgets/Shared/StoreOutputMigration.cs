using System.Text.Json.Nodes;
using NeuRail.Core.Model;
using NeuRail.Core.Serialization;
using NeuRail.Widgets.Media;
using NeuRail.Widgets.Outputs;
using NeuRail.Widgets.Stores;

namespace NeuRail.Widgets.Shared;

/// <summary>
/// Upgrades a version 1 file widget, which saved its files to a store, to version 2, which keeps them in the workspace
/// and outputs links (DEC-099). The widget loses its Save as, If the file exists and (when it only wrote there) Store
/// properties; its File name comes from Save as. When it had a store, a Save to Store widget is added beside it, linked
/// to its file outputs, with the same store, place and If the file exists, so a run saves the same files as before; links
/// from the old Path output move to that widget's Path.
/// </summary>
public abstract class StoreOutputMigration : IWidgetMigration
{
    /// <summary>How far right of the widget the added Save to Store goes, in canvas pixels.</summary>
    public const double Offset = 320;

    private const string StoreProperty = "store";
    private const string IfExistsProperty = "ifExists";
    private const string FileNameProperty = "fileName";
    private const string SavedPathPort = "savedPath";

    /// <inheritdoc />
    public abstract string WidgetType { get; }

    /// <inheritdoc />
    public int FromVersion => 1;

    /// <summary>The version 1 property that named the saved file: <c>saveAs</c>, or <c>path</c>.</summary>
    protected virtual string SaveAsProperty => "saveAs";

    /// <summary>Whether the widget still reads from its Store, so the property stays.</summary>
    protected abstract bool ReadsFromStore { get; }

    /// <summary>The version 2 file outputs, in the order Save to Store gets them; the first names the family.</summary>
    protected abstract IReadOnlyList<string> FileOutputs { get; }

    /// <summary>The main file's extensions; a Save as ending in one keeps its exact name in the store.</summary>
    protected abstract IReadOnlyList<string> Extensions { get; }

    /// <summary>Version 1 outputs that became version 2 outputs, old id to new id; their links move.</summary>
    protected virtual IReadOnlyDictionary<string, string> RenamedOutputs { get; } = new Dictionary<string, string>();

    /// <summary>Whether an empty Store or Save as falls back to the deck's, as the version 1 widget did.</summary>
    protected virtual bool FollowsTheDeck => false;

    /// <inheritdoc />
    public WidgetMigrationResult Migrate(WorkflowDocument workflow, WidgetNode node)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        ArgumentNullException.ThrowIfNull(node);
        var properties = node.Properties?.DeepClone().AsObject() ?? [];
        var store = Text(properties, StoreProperty);
        var saveAs = Text(properties, SaveAsProperty).Replace('\\', '/');
        var ifExists = properties[IfExistsProperty]?.DeepClone();
        if (FollowsTheDeck && (store.Length == 0 || saveAs.Length == 0) && DeckSave(workflow, node) is { } deck)
        {
            store = store.Length == 0 ? deck.Store : store;
            saveAs = saveAs.Length == 0 ? deck.Folder : saveAs;
        }

        properties.Remove(SaveAsProperty);
        properties.Remove(IfExistsProperty);
        if (!ReadsFromStore)
        {
            properties.Remove(StoreProperty);
        }

        var fileName = FileName(saveAs);
        if (fileName.Length > 0)
        {
            properties[FileNameProperty] = fileName;
        }

        var links = workflow.Links.Select(link => Renamed(link, node.Id)).ToList();
        var widgets = workflow.Widgets.Select(candidate => candidate.Id == node.Id ? candidate with { Properties = properties } : candidate).ToList();
        string message;
        if (store.Length > 0)
        {
            var saveId = FreeId(workflow, node.Id + "-save");
            var saveProperties = new JsonObject
            {
                [StoreProperty] = store,
                ["path"] = PathOf(saveAs, fileName),
            };
            if (ifExists is not null)
            {
                saveProperties[IfExistsProperty] = ifExists;
            }

            widgets.Add(new WidgetNode
            {
                Id = saveId,
                Type = SaveToStoreWidget.TypeId,
                Version = 1,
                Label = node.Label is { Length: > 0 } label ? $"Save {label}" : null,
                Position = new Position(node.Position.X + Offset, node.Position.Y),
                Properties = saveProperties,
            });
            links = [.. links.Select(link => link.From == $"{node.Id}.{SavedPathPort}" ? link with { From = $"{saveId}.{SavedPathPort}" } : link)];
            links.AddRange(FileOutputs.Select(port => new Link($"{node.Id}.{port}", $"{saveId}.files")));
            message = $"Its files now stay in the workspace and its outputs are links; the added Save to Store \"{saveId}\" saves them to {store} as before.";
        }
        else
        {
            var dropped = links.RemoveAll(link => link.From == $"{node.Id}.{SavedPathPort}");
            message = dropped > 0
                ? "Its files now stay in the workspace and its outputs are links; its Path output is gone, so its links were removed. Add a Save to Store to save the files."
                : "Its files now stay in the workspace and its outputs are links. Add a Save to Store to save them to a store.";
        }

        return new WidgetMigrationResult(workflow with { Widgets = widgets, Links = links }, message);
    }

    private Link Renamed(Link link, string id)
    {
        if (!link.From.StartsWith(id + ".", StringComparison.Ordinal))
        {
            return link;
        }

        var port = link.From[(id.Length + 1)..];
        return RenamedOutputs.TryGetValue(port, out var renamed) ? link with { From = $"{id}.{renamed}" } : link;
    }

    // The store path: a Save as ending in the main extension keeps its name; otherwise its folder, and File name the rest.
    private string PathOf(string saveAs, string fileName)
    {
        if (saveAs.EndsWith('/'))
        {
            return saveAs.TrimEnd('/');
        }

        if (Extensions.Any(extension => saveAs.EndsWith(extension, StringComparison.OrdinalIgnoreCase)))
        {
            return saveAs;
        }

        var slash = saveAs.LastIndexOf('/');
        return fileName.Length == 0 || slash < 0 ? (fileName.Length == 0 ? saveAs : string.Empty) : saveAs[..slash];
    }

    private static string FileName(string saveAs)
    {
        var name = saveAs[(saveAs.LastIndexOf('/') + 1)..];
        return name.Trim();
    }

    private static string Text(JsonObject properties, string name) =>
        properties[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text.Trim() : string.Empty;

    private static string FreeId(WorkflowDocument workflow, string wanted)
    {
        var stem = wanted.Length > 60 ? wanted[..60] : wanted;
        var candidate = stem;
        for (var number = 2; workflow.Widgets.Any(node => node.Id == candidate); number++)
        {
            candidate = $"{stem}-{number}";
        }

        return candidate;
    }

    // Where the deck feeding this widget was saved: the Presentation's store and folder, before or after its own upgrade.
    private static (string Store, string Folder)? DeckSave(WorkflowDocument workflow, WidgetNode node)
    {
        var from = workflow.Links.FirstOrDefault(link => link.To == $"{node.Id}.deck")?.From;
        var dot = from?.IndexOf('.', StringComparison.Ordinal) ?? -1;
        if (from is null || dot < 0)
        {
            return null;
        }

        var producerId = from[..dot];
        var producer = workflow.Widgets.FirstOrDefault(candidate => candidate.Id == producerId);
        if (producer is null || producer.Type != PresentationWidget.TypeId || producer.Properties is not { } properties)
        {
            return null;
        }

        if (producer.Version == 1)
        {
            return (Text(properties, StoreProperty), Folder(Text(properties, "saveAs")));
        }

        var saveId = workflow.Links
            .Where(link => link.From == $"{producerId}.deckFile" && link.To.EndsWith(".files", StringComparison.Ordinal))
            .Select(link => link.To[..link.To.LastIndexOf('.')])
            .FirstOrDefault();
        var save = workflow.Widgets.FirstOrDefault(candidate => candidate.Id == saveId && candidate.Type == SaveToStoreWidget.TypeId);
        if (save?.Properties is not { } saveProperties)
        {
            return null;
        }

        var path = Text(saveProperties, "path");
        return (Text(saveProperties, StoreProperty), path.EndsWith(".pptx", StringComparison.OrdinalIgnoreCase) ? Folder(path) : path.Length == 0 ? path : path.TrimEnd('/') + "/");
    }

    private static string Folder(string path)
    {
        var slash = path.Replace('\\', '/').LastIndexOf('/');
        return slash < 0 ? string.Empty : path[..(slash + 1)];
    }
}

/// <summary>Presentation version 1 to 2 (DEC-099): the deck and handout become links; the Store stays for reading.</summary>
public sealed class PresentationStoreOutputMigration : StoreOutputMigration
{
    /// <inheritdoc />
    public override string WidgetType => PresentationWidget.TypeId;

    /// <inheritdoc />
    protected override bool ReadsFromStore => true;

    /// <inheritdoc />
    protected override IReadOnlyList<string> FileOutputs { get; } = ["deckFile", "handoutFile"];

    /// <inheritdoc />
    protected override IReadOnlyList<string> Extensions { get; } = [".pptx"];
}

/// <summary>Doodle Video version 1 to 2 (DEC-099): the video, captions and render plan become links.</summary>
public sealed class DoodleVideoStoreOutputMigration : StoreOutputMigration
{
    /// <inheritdoc />
    public override string WidgetType => DoodleVideoWidget.TypeId;

    /// <inheritdoc />
    protected override bool ReadsFromStore => true;

    /// <inheritdoc />
    protected override bool FollowsTheDeck => true;

    /// <inheritdoc />
    protected override IReadOnlyList<string> FileOutputs { get; } = ["video", "captionsFile", "renderPlan"];

    /// <inheritdoc />
    protected override IReadOnlyList<string> Extensions { get; } = [".mp4"];

    /// <inheritdoc />
    protected override IReadOnlyDictionary<string, string> RenamedOutputs { get; } = new Dictionary<string, string>
    {
        ["captionsPath"] = "captionsFile",
        ["renderPlanPath"] = "renderPlan",
    };
}

/// <summary>Audio Narration version 1 to 2 (DEC-099): the MP3 and transcript become file links.</summary>
public sealed class AudioNarrationStoreOutputMigration : StoreOutputMigration
{
    /// <inheritdoc />
    public override string WidgetType => AudioNarrationWidget.TypeId;

    /// <inheritdoc />
    protected override bool ReadsFromStore => true;

    /// <inheritdoc />
    protected override bool FollowsTheDeck => true;

    /// <inheritdoc />
    protected override IReadOnlyList<string> FileOutputs { get; } = ["audio", "transcriptFile"];

    /// <inheritdoc />
    protected override IReadOnlyList<string> Extensions { get; } = [".mp3"];

    /// <inheritdoc />
    protected override IReadOnlyDictionary<string, string> RenamedOutputs { get; } = new Dictionary<string, string>
    {
        ["audioLink"] = "audio",
        ["transcriptLink"] = "transcriptFile",
    };
}

/// <summary>Document Writer version 1 to 2 (DEC-099): each format becomes a link; its Store only wrote, so it goes.</summary>
public sealed class DocumentWriterStoreOutputMigration : StoreOutputMigration
{
    /// <inheritdoc />
    public override string WidgetType => DocumentWriterWidget.TypeId;

    /// <inheritdoc />
    protected override bool ReadsFromStore => false;

    /// <inheritdoc />
    protected override IReadOnlyList<string> FileOutputs { get; } = ["wordFile", "pdfFile", "markdownFile"];

    /// <inheritdoc />
    protected override IReadOnlyList<string> Extensions { get; } = [];
}

/// <summary>Spreadsheet Writer version 1 to 2 (DEC-099): the workbook becomes a link; Path becomes File name.</summary>
public sealed class SpreadsheetWriterStoreOutputMigration : StoreOutputMigration
{
    /// <inheritdoc />
    public override string WidgetType => SpreadsheetWriterWidget.TypeId;

    /// <inheritdoc />
    protected override string SaveAsProperty => "path";

    /// <inheritdoc />
    protected override bool ReadsFromStore => false;

    /// <inheritdoc />
    protected override IReadOnlyList<string> FileOutputs { get; } = ["file"];

    /// <inheritdoc />
    protected override IReadOnlyList<string> Extensions { get; } = [".xlsx", ".csv"];
}
