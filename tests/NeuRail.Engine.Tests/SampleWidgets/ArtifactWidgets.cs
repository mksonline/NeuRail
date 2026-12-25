using Microsoft.Extensions.DependencyInjection;
using NeuRail.Core.Artifacts;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;

namespace NeuRail.Engine.Tests.SampleWidgets;

/// <summary>Reads one file of a store, so the read-aware step cache (DEC-092) can reuse it while the file is unchanged.</summary>
[Widget("test.file-reader", "File Reader", "Testing")]
public sealed class FileReaderWidget : WidgetBase
{
    [Output("Text")]
    public Output<string> Text { get; } = new();

    [Property("Store", Editor = Editors.Store)]
    public string Store { get; set; } = "Docs";

    [Property("Path")]
    public string Path { get; set; } = "a.txt";

    protected override async Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        await using var content = await context.Services.GetRequiredService<IDocumentStores>().OpenReadAsync(Store, Path, cancellationToken);
        using var reader = new StreamReader(content);
        context.Set(Text, await reader.ReadToEndAsync(cancellationToken));
    }
}

/// <summary>Lists a store's folder, so a file added to it is a changed read.</summary>
[Widget("test.folder-lister", "Folder Lister", "Testing")]
public sealed class FolderListerWidget : WidgetBase
{
    [Output("Text")]
    public Output<string> Text { get; } = new();

    [Property("Store", Editor = Editors.Store)]
    public string Store { get; set; } = "Docs";

    protected override async Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        var items = await context.Services.GetRequiredService<IDocumentStores>().ListAsync(Store, string.Empty, cancellationToken);
        context.Set(Text, string.Join(",", items.Select(item => item.Path)));
    }
}

/// <summary>Writes a file to a store, so its step is never kept.</summary>
[Widget("test.file-writer", "File Writer", "Testing")]
public sealed class FileWriterWidget : WidgetBase
{
    [Output("Text")]
    public Output<string> Text { get; } = new();

    [Property("Store", Editor = Editors.Store)]
    public string Store { get; set; } = "Docs";

    protected override async Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        await context.Services.GetRequiredService<IDocumentStores>().AddAsync(Store, "out.txt", new MemoryStream("written"u8.ToArray()), cancellationToken);
        context.Set(Text, "written");
    }
}

/// <summary>Reports issues of its own through <see cref="IWidgetContext.ReportIssue"/>.</summary>
[Widget("test.reporter", "Reporter", "Testing")]
public sealed class ReporterWidget : WidgetBase
{
    [Output("Text")]
    public Output<string> Text { get; } = new();

    [Property("Count")]
    public int Count { get; set; } = 1;

    /// <summary>Offers fixes for another widget and for a property it doesn't have.</summary>
    public override IEnumerable<ValidationIssue> Validate() => Count >= 0 ? [] :
    [
        ValidationIssue.Error("FCH3003", "Too few.").AtPath("count") with { Fix = new IssueFix("Clear it", "other", "count"), Target = new IssueTarget { WidgetId = "other" } },
        ValidationIssue.Error("FCH3003", "Odd.") with { Fix = new IssueFix("Clear it", "other", "title") },
    ];

    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        for (var i = 0; i < Count; i++)
        {
            context.ReportIssue(ValidationIssue.Warning("FCH6004", $"Value {i} came back empty, key sk-proj-abcdefghijklmnopqrstuvwxyz0123456789.") with
            {
                Fix = new IssueFix("Clear sk-proj-abcdefghijklmnopqrstuvwxyz0123456789", "other", "count"),
                Target = new IssueTarget { WidgetId = "other" },
            });
        }

        context.Set(Text, "reported");
        return Task.CompletedTask;
    }
}

/// <summary>Makes a drawing once per text and reuses it after, through <see cref="IWidgetContext.Artifacts"/>.</summary>
[Widget("test.drawer", "Drawer", "Testing")]
public sealed class DrawerWidget : WidgetBase
{
    [Input("Text")]
    public Input<string> Source { get; } = new();

    [Output("Text")]
    public Output<string> Text { get; } = new();

    /// <summary>Corrections (DEC-093): left out of the widget's definition, so changing them keeps its artifacts.</summary>
    [Property("Corrections", Group = PropertyGroup.Advanced)]
    public IReadOnlyList<Override> Overrides { get; set; } = [];

    protected override async Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        var text = context.Get(Source) ?? string.Empty;
        var key = ArtifactKey.Create("draw", 1, inputs: [ArtifactHash.OfText(text)]);
        if (await context.Artifacts.TryGetTextAsync(key, cancellationToken) is { } kept)
        {
            context.Set(Text, "reused " + kept);
            return;
        }

        var drawing = ArtifactDraft.Text(ArtifactFolder.Renders, "drawing", "preview", $"<svg>{text}</svg>", "image/svg+xml") with { Key = key };
        await context.Artifacts.PutAsync(drawing, cancellationToken);
        context.Set(Text, "drew " + text);
    }
}

/// <summary>Reports an issue, keeps an artifact, then fails: a failed step still raises what it reported (DEC-093).</summary>
[Widget("test.failing-reporter", "Failing Reporter", "Testing")]
public sealed class FailingReporterWidget : WidgetBase
{
    [Output("Text")]
    public Output<string> Text { get; } = new();

    protected override async Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        await context.Artifacts.PutAsync(ArtifactDraft.Json(ArtifactFolder.Inferences, "doc", "decisions", new System.Text.Json.Nodes.JsonObject()), cancellationToken);
        context.ReportIssue(ValidationIssue.Error(IssueCodes.RejectedGuess, "You rejected the guess for doc."));
        throw new WidgetException("You rejected a guess.", "Fix the input or drop the correction.");
    }
}

/// <summary>Keeps a file in the workspace and outputs its link (DEC-099), so the step event can name the file.</summary>
[Widget("test.file-maker", "File Maker", "Testing")]
public sealed class FileMakerWidget : WidgetBase
{
    [Output("File")]
    public Output<NeuRail.Core.Data.FileLink> File { get; } = new();

    protected override async Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        var kept = await context.Artifacts.PutAsync(new ArtifactDraft(ArtifactFolder.Files, "q3", "deck", NeuRail.Core.Artifacts.MediaTypes.Pptx, "PK"u8.ToArray()), cancellationToken)
            ?? throw new WidgetException("Not kept.", "Give the run a project.");
        context.Set(File, new NeuRail.Core.Data.FileLink(NeuRail.Core.Data.FileLink.NameOf(kept), kept));
    }
}

/// <summary>Keeps its text as a file and reports the label the engine gives the step (DEC-099).</summary>
[Widget("test.label-keeper", "Label Keeper", "Testing")]
public sealed class LabelKeeperWidget : WidgetBase
{
    [Input("Text")]
    public Input<string> Text { get; } = new();

    [Output("Label")]
    public Output<string> Label { get; } = new();

    [Output("File")]
    public Output<NeuRail.Core.Data.FileLink> File { get; } = new();

    /// <summary>A label the widget puts on its file itself, which the engine may only raise; Public puts none.</summary>
    [Property("Own label")]
    public NeuRail.Core.Data.Sensitivity OwnLabel { get; set; } = NeuRail.Core.Data.Sensitivity.Public;

    protected override async Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        var text = context.Get(Text) ?? string.Empty;
        var kept = await context.Artifacts.PutAsync(ArtifactDraft.Text(ArtifactFolder.Files, "kept", "file", text, "text/plain") with { Sensitivity = OwnLabel == NeuRail.Core.Data.Sensitivity.Public ? null : OwnLabel }, cancellationToken)
            ?? throw new WidgetException("Not kept.", "Give the run a project.");
        context.Set(File, new NeuRail.Core.Data.FileLink(NeuRail.Core.Data.FileLink.NameOf(kept), kept));
        context.Set(Label, context.Sensitivity?.ToString() ?? "unknown");
    }
}
