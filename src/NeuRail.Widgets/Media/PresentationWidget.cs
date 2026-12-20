using System.Text;
using System.Text.Json.Nodes;
using NeuRail.Core.Artifacts;
using NeuRail.Core.Services;
using NeuRail.Core.Storyboards;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.Widgets.Media.Presentation;
using NeuRail.Widgets.Shared;
using NeuRail.Widgets.Stores;
using Microsoft.Extensions.DependencyInjection;
using Corrections = NeuRail.Core.Artifacts.Overrides;

namespace NeuRail.Widgets.Media;

/// <summary>
/// Turns a storyboard written outside NeuRail (DEC-084, DEC-085) and the workbooks and pictures in a store folder into a
/// PowerPoint deck with speaker notes and a deck package (R3.4–R3.11). The storyboard comes from a file in the folder or
/// from the Storyboard text input; SOURCES and IMAGES name files in the folder. Every inference (a column guessed, a join
/// assumed) is a warning in the Issues tab and a decision in the Decisions tab; errors stop the run.
/// </summary>
[Widget(TypeId, "Presentation", "Media", Icon = "Slideshow",
    Description = "Builds a PowerPoint deck with charts and speaker notes from a storyboard and the workbooks in a store folder.")]
public sealed class PresentationWidget : WidgetBase
{
    /// <summary>The widget's type id.</summary>
    public const string TypeId = "flowchemy.presentation";

    /// <summary>The largest storyboard file, in bytes.</summary>
    public const int MaxStoryboardBytes = 20 * 1024 * 1024;

    /// <summary>The version of the slide data: raise it when the same inputs give different tables.</summary>
    public const int DataVersion = 1;

    /// <summary>Storyboard text from another widget, instead of a storyboard file.</summary>
    [Input("Storyboard text", Required = false, Description = "The storyboard as text, such as a Text Input's; leave the Storyboard file empty then.")]
    public Input<string> StoryboardText { get; } = new();

    /// <summary>The saved deck's path.</summary>
    [Output("Path", Description = "The path of the saved .pptx inside the store.")]
    public Output<string> SavedPath { get; } = new();

    /// <summary>The document store, as <c>$store:Name</c>.</summary>
    [Property("Store", Required = true, Editor = Editors.Store, Placeholder = "e.g. $store:Steering",
        Description = "The store with the workbooks, pictures and storyboard; the deck is saved here too.")]
    public string Store { get; set; } = string.Empty;

    /// <summary>The folder inside the store where SOURCES and IMAGES files are; empty for the top folder.</summary>
    [Property("Folder", Editor = Editors.Path, Placeholder = "e.g. Q3", Description = "The folder with the files the storyboard names; empty for the store's top folder.")]
    public string? Folder { get; set; }

    /// <summary>The storyboard file in <see cref="Folder"/>: .docx, .txt or .md.</summary>
    [Property("Storyboard", Editor = Editors.Path, Placeholder = "e.g. storyboard.docx", Description = "The storyboard file in the folder (.docx, .txt or .md), or link Storyboard text instead.")]
    public string? Storyboard { get; set; }

    /// <summary>The template (.potx or .pptx) in <see cref="Folder"/>; empty for the built-in one.</summary>
    [Property("Template", Editor = Editors.Path, Placeholder = "e.g. corporate.potx", Description = "Your .potx or .pptx; empty for the built-in Clean corporate style.")]
    public string? Template { get; set; }

    /// <summary>A logo picture in <see cref="Folder"/>, shown on every slide unless the template has one.</summary>
    [Property("Logo", Editor = Editors.Path, Placeholder = "e.g. company_logo.png")]
    public string? Logo { get; set; }

    /// <summary>The deck's path inside <see cref="Store"/>.</summary>
    [Property("Save as", Required = true, Editor = Editors.Path, Placeholder = "e.g. Decks/steering-q3.pptx",
        Description = "The deck's name; the package folder and the handout PDF share it.")]
    public string SaveAs { get; set; } = string.Empty;

    /// <summary>What to do when the deck's name is taken.</summary>
    [Property("If the file exists", Description = "A file is never overwritten: add a number to the names, or stop with an error.")]
    public ExistingFile IfExists { get; set; } = ExistingFile.AddNumber;

    /// <summary>Whether to write a handout PDF of the slides with their notes.</summary>
    [Property("Handout PDF", Description = "A PDF with each slide's text and notes. Not in drafts.")]
    public bool Handout { get; set; } = true;

    /// <summary>The saved assistant that writes missing notes and shortens long text; empty for rules only.</summary>
    [Property("Assistant", Description = "A saved assistant that writes missing speaker notes and reads diagrams. Empty: notes come from rules and the data.")]
    public AssistantRef Assistant { get; set; }

    /// <summary>The user's corrections of the widget's guesses, made in the Decisions tab (DEC-093).</summary>
    [Property("Corrections", Group = PropertyGroup.Advanced, Description = "Your corrections of column matches and joins, made in the Decisions tab. Each applies while its input is unchanged.")]
    public IReadOnlyList<Override> Overrides { get; set; } = [];

    /// <inheritdoc />
    public override IEnumerable<ValidationIssue> Validate()
    {
        if (StoreField.Check(Store, "store") is { } issue)
        {
            yield return issue;
        }

        foreach (var (value, path, extensions) in new[]
        {
            (Storyboard, "storyboard", new[] { ".docx", ".txt", ".md" }),
            (Template, "template", [".potx", ".pptx"]),
            (Logo, "logo", [".png", ".jpg", ".jpeg"]),
        })
        {
            if (!string.IsNullOrWhiteSpace(value) && !extensions.Contains(Path.GetExtension(value.Trim()).ToLowerInvariant()))
            {
                yield return ValidationIssue.Error(IssueCodes.InvalidPropertyValue, $"\"{value.Trim()}\" isn't a {string.Join(", ", extensions)} file.", $"Pick a {string.Join(" or ", extensions)} file.").AtPath(path);
            }
        }

        var saveAs = StoreField.Normalize(SaveAs);
        if (saveAs.Length > 0 && !saveAs.EndsWith(".pptx", StringComparison.OrdinalIgnoreCase) && Path.GetExtension(saveAs).Length > 0)
        {
            yield return ValidationIssue.Error(IssueCodes.InvalidPropertyValue, "\"Save as\" names a .pptx file.", "End the name in .pptx, or leave the extension out.").AtPath("saveAs");
        }
    }

    /// <inheritdoc />
    protected override async Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        var stores = context.Services.GetRequiredService<IDocumentStores>();
        var store = StoreField.NameOf(Store)!;
        var folder = StoreField.Normalize(Folder);
        var loader = new WorkbookLoader(stores, context.Services.GetRequiredService<IWorkbookReader>(), store, folder);
        var findings = new DeckFindings(Overrides);
        var (text, _) = await ReadStoryboardAsync(context, loader, cancellationToken);
        var read = StoryboardParser.Parse(text);
        foreach (var issue in read.Issues)
        {
            findings.Add(0, issue);
        }

        if (read.Document.Kind != StoryboardKind.Presentation)
        {
            findings.Error(0, IssueCodes.StoryboardSyntax, $"This is a {read.Document.Kind.ToString().ToUpperInvariant()} storyboard; Presentation reads PRESENTATION storyboards.", "Start the storyboard with the line PRESENTATION, or link it to the widget it was written for.");
        }

        var data = new SlideData(loader, findings);
        var tables = new List<(StoryboardSlide Slide, SlideTable Table)>();
        if (!read.HasErrors)
        {
            foreach (var slide in read.Document.Slides)
            {
                if (await data.ResolveAsync(read.Document, slide, cancellationToken) is { } table)
                {
                    tables.Add((slide, table));
                }
            }
        }

        await KeepAsync(context, tables, findings, loader, cancellationToken);
        Report(context, findings);
        context.Set(SavedPath, string.Empty);
        context.Publish(Summary(read.Document, tables), $"Storyboard: {read.Document.Slides.Count} slides");
    }

    // The storyboard's text: from the input or the file, exactly one (FCH8003).
    private async Task<(string Text, IReadOnlyList<StoryboardPicture> Pictures)> ReadStoryboardAsync(IWidgetContext context, WorkbookLoader loader, CancellationToken cancellationToken)
    {
        var linked = context.IsLinked(StoryboardText) ? context.Get(StoryboardText) : null;
        var hasFile = !string.IsNullOrWhiteSpace(Storyboard);
        if (hasFile == linked is not null)
        {
            var (message, recommendation) = hasFile
                ? ("Presentation got both a storyboard file and storyboard text.", "Clear the Storyboard file, or unlink Storyboard text.")
                : ("Presentation has no storyboard.", "Set Storyboard to a file in the folder, or link storyboard text to it.");
            context.ReportIssue(ValidationIssue.Error(IssueCodes.StoryboardMissing, message, recommendation));
            throw new WidgetException(message, recommendation);
        }

        if (linked is not null)
        {
            return (linked, []);
        }

        var name = Storyboard!.Trim();
        if (await loader.FindAsync(name, cancellationToken) is not { } path)
        {
            const string recommendation = "Copy the storyboard into the widget's folder, or fix the Storyboard file name.";
            var message = $"The folder has no storyboard \"{name}\".";
            context.ReportIssue(ValidationIssue.Error(IssueCodes.StoryboardMissing, message, recommendation));
            throw new WidgetException(message, recommendation);
        }

        using var copy = await loader.ReadAllAsync(path, MaxStoryboardBytes, cancellationToken);
        if (path.EndsWith(".docx", StringComparison.OrdinalIgnoreCase))
        {
            var file = await context.Services.GetRequiredService<IStoryboardFileReader>().ReadAsync(copy, name, cancellationToken);
            return (file.Text, file.Pictures);
        }

        using var reader = new StreamReader(copy, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return (await reader.ReadToEndAsync(cancellationToken), []);
    }

    // Each slide's table and each slide's decisions are kept as artifacts (DEC-092, DEC-093).
    private static async Task KeepAsync(
        IWidgetContext context, List<(StoryboardSlide Slide, SlideTable Table)> tables, DeckFindings findings, WorkbookLoader loader, CancellationToken cancellationToken)
    {
        foreach (var (slide, table) in tables)
        {
            var key = ArtifactKey.Create("slide-table", DataVersion, new JsonObject { ["data"] = string.Join("\n", table.Sources), ["matchOn"] = slide.MatchOn }, loader.Hashes.Values.Order(StringComparer.Ordinal));
            await context.Artifacts.PutAsync(ArtifactDraft.Json(ArtifactFolder.Sources, SlideData.Subject(slide.Number), "table", ArtifactJson.Table(table.Table)) with
            {
                Key = key,
                Sensitivity = ArtifactJson.Highest(table.Table),
            }, cancellationToken);
        }

        foreach (var (subject, inferences) in findings.Inferences)
        {
            await context.Artifacts.PutAsync(Inferences.Draft(subject, inferences), cancellationToken);
        }
    }

    // Issues to the Issues tab; corrections applied to the terminal; stale ones as FCH6006; the first error stops the run.
    private void Report(IWidgetContext context, DeckFindings findings)
    {
        if (Corrections.Trace(findings.Applied) is { } trace)
        {
            context.RaiseTrace(trace);
        }

        var stale = findings.Stale.Concat(Corrections.Unmatched(Overrides, findings.Inferences.Values.SelectMany(list => list))).Distinct().ToList();
        if (stale.Count > 0)
        {
            findings.Warning(0, IssueCodes.StaleCorrection, $"{stale.Count} correction{(stale.Count == 1 ? string.Empty : "s")} of yours no longer appl{(stale.Count == 1 ? "ies" : "y")}, because the storyboard or the data behind it changed ({string.Join(", ", stale.Take(5).Select(correction => correction.Subject))}).", "Open the Decisions tab to re-attach or drop it. It isn't applied until you do.");
        }

        foreach (var (_, issue) in findings.Issues)
        {
            context.ReportIssue(issue);
        }

        if (findings.Issues.FirstOrDefault(found => found.Issue.Severity == IssueSeverity.Error) is { Issue: { } error })
        {
            var more = findings.Issues.Count(found => found.Issue.Severity == IssueSeverity.Error) - 1;
            throw new WidgetException(error.Message + (more > 0 ? $" ({more} more in the Issues tab.)" : string.Empty), error.Recommendation);
        }
    }

    private static string Summary(StoryboardDocument storyboard, List<(StoryboardSlide Slide, SlideTable Table)> tables)
    {
        var text = new StringBuilder();
        text.Append("# ").AppendLine(storyboard.Title ?? "Presentation").AppendLine();
        foreach (var slide in storyboard.Slides)
        {
            text.Append("- Slide ").Append(slide.Number).Append(slide.Title.Length > 0 ? " – " + slide.Title : string.Empty);
            if (tables.FirstOrDefault(entry => entry.Slide == slide).Table is { } table)
            {
                text.Append(": ").Append(table.Table.Rows.Count).Append(" rows × ").Append(table.Table.Columns.Count).Append(" columns (").Append(string.Join("; ", table.Sources)).Append(')');
            }

            text.AppendLine();
        }

        return text.ToString();
    }
}
