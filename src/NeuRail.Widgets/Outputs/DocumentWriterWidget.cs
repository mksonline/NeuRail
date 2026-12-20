using System.Text;
using System.Text.Json.Nodes;
using NeuRail.Core.Artifacts;
using NeuRail.Core.Data;
using NeuRail.Core.Rendering;
using NeuRail.Core.Runs;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.Widgets.Shared;
using NeuRail.Widgets.Stores;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Outputs;

/// <summary>
/// Writes a report (R3.3, DEC-094): Markdown text, tables, charts and answers with their sources, in the order they are
/// linked, become one <see cref="DocumentPlan"/>, written as Word (native charts with their data, through
/// <see cref="IDocumentWriter"/>), PDF (standard fonts, vector charts) and Markdown, saved as one family in a document
/// store (<c>renewal-risks.docx</c>, <c>.pdf</c>, <c>.md</c>) and never overwriting. Raw HTML, images and links other than
/// http, https and mailto are left out (FCH6009). Each file is kept as an artifact keyed by the plan, so an unchanged
/// report isn't written again. A draft writes Markdown only, saved as <c>…draft.md</c>; a plan preview saves nothing.
/// </summary>
[Widget(TypeId, "Document Writer", "Outputs", Icon = "Description", DraftProfile = "Markdown only",
    Description = "Writes text, tables, charts and answers as a Word document, a PDF and Markdown in a document store. It never overwrites a file.")]
public sealed class DocumentWriterWidget : WidgetBase
{
    /// <summary>The widget's type id.</summary>
    public const string TypeId = "flowchemy.document-writer";

    /// <summary>The largest file it writes, in bytes.</summary>
    public const int MaxFileBytes = 20 * 1024 * 1024;

    /// <summary>The most linked values one document holds.</summary>
    public const int MaxParts = 50;

    /// <summary>The version of the rendering: raise it when the writers render the same plan differently.</summary>
    public const int RenderVersion = 1;

    /// <summary>Markdown text: headings, paragraphs, lists, bold and italic, links and tables.</summary>
    [Input("Text", Required = false, Multiple = true, Description = "Markdown text, such as a model's report.")]
    public Input<string> Text { get; } = new();

    /// <summary>Tables, each drawn as a table under its name.</summary>
    [Input("Tables", Required = false, Multiple = true, Description = "Tables, such as Calculate's result.")]
    public Input<Table> Tables { get; } = new();

    /// <summary>Charts: native in Word, vector in PDF, their data in Markdown.</summary>
    [Input("Charts", Required = false, Multiple = true, Description = "Charts from the Chart widget.")]
    public Input<Chart> Charts { get; } = new();

    /// <summary>Answers, each with its sources when Include citations is on.</summary>
    [Input("Answers", Required = false, Multiple = true, Description = "Answers from Chat, with their sources.")]
    public Input<Answer> Answers { get; } = new();

    /// <summary>The path of the first file saved.</summary>
    [Output("Path", Description = "The path of the first file saved, inside the store.")]
    public Output<string> SavedPath { get; } = new();

    /// <summary>Whether it writes a Word document.</summary>
    [Property("Word (.docx)", Description = "A Word document with native charts.")]
    public bool Word { get; set; } = true;

    /// <summary>Whether it writes a PDF.</summary>
    [Property("PDF", Description = "A PDF in the standard Helvetica fonts, with charts drawn as vectors. Basic Latin text: accents are dropped.")]
    public bool Pdf { get; set; } = true;

    /// <summary>Whether it writes Markdown.</summary>
    [Property("Markdown (.md)", Description = "A Markdown file; charts become their data as a table.")]
    public bool Markdown { get; set; } = true;

    /// <summary>The document's title.</summary>
    [Property("Title", Placeholder = "e.g. Renewal risks")]
    public string? Title { get; set; }

    /// <summary>Whether answers list their sources.</summary>
    [Property("Include citations", Description = "List each answer's sources under it.")]
    public bool IncludeCitations { get; set; } = true;

    /// <summary>The document store, as <c>$store:Name</c>.</summary>
    [Property("Store", Required = true, Editor = Editors.Store, Placeholder = "e.g. $store:Reports")]
    public string Store { get; set; } = string.Empty;

    /// <summary>The files' name inside <see cref="Store"/>, without an extension: each format adds its own.</summary>
    [Property("Save as", Required = true, Editor = Editors.Path, Placeholder = "e.g. renewal-risks",
        Description = "The files' name without an extension; each format adds its own (.docx, .pdf, .md).")]
    public string SaveAs { get; set; } = string.Empty;

    /// <summary>What to do when a file of the family exists.</summary>
    [Property("If the file exists", Description = "A file is never overwritten: add a number to the names, or stop with an error.")]
    public ExistingFile IfExists { get; set; } = ExistingFile.AddNumber;

    /// <inheritdoc />
    public override IEnumerable<ValidationIssue> Validate()
    {
        if (StoreField.Check(Store, "store") is { } issue)
        {
            yield return issue;
        }

        if (!Word && !Pdf && !Markdown)
        {
            yield return ValidationIssue.Error(IssueCodes.InvalidPropertyValue, "Choose at least one format.", "Turn on Word, PDF or Markdown.").AtPath("word");
        }

        if (Title is { Length: > 200 })
        {
            yield return ValidationIssue.Error(IssueCodes.InvalidPropertyValue, "Keep the title to 200 characters.", "Shorten the title.").AtPath("title");
        }

        if (StoreField.Normalize(SaveAs).EndsWith('.'))
        {
            yield return ValidationIssue.Error(IssueCodes.InvalidPropertyValue, "\"Save as\" can't end in a dot.", "Write the name without an extension, such as renewal-risks.").AtPath("saveAs");
        }
    }

    /// <inheritdoc />
    protected override async Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        var notes = new SortedSet<string>(StringComparer.Ordinal);
        var (plan, sensitivity) = Plan(context, notes);
        var formats = new QualityProfile<IReadOnlyList<DocumentFormatKind>>([DocumentFormatKind.Markdown], Formats()).For(context.Run.Mode);
        var family = Family(StoreField.Normalize(SaveAs));
        var files = new List<(string Extension, byte[] Content)>(formats.Count);
        foreach (var format in formats)
        {
            files.Add((Extension(format), await RenderAsync(context, plan, format, family, sensitivity, notes, cancellationToken)));
        }

        if (notes.Count > 0)
        {
            context.ReportIssue(ValidationIssue.Warning(
                IssueCodes.ContentLeftOut,
                $"The document leaves out {string.Join(", ", notes)}.",
                "Documents hold no raw HTML or remote images, link only http, https and mailto, and PDFs show basic Latin text without most accents."));
        }

        if (context.Run.Mode == RunMode.PlanPreview)
        {
            // A plan preview shows what would be written and saves nothing (DEC-089).
            context.Publish(Encoding.UTF8.GetString(files[0].Content), "Plan preview: nothing saved");
            return;
        }

        var stores = context.Services.GetRequiredService<IDocumentStores>();
        var paths = await StoreFileSaver.SaveFamilyAsync(stores, StoreField.NameOf(Store)!, family, files, IfExists, context.Run.Mode, cancellationToken);
        context.Set(SavedPath, paths[0]);
        var markdown = files.FirstOrDefault(file => file.Extension == ".md").Content ?? Encoding.UTF8.GetBytes(MarkdownWriter.Write(plan));
        context.Publish(Encoding.UTF8.GetString(markdown), string.Join(", ", paths));
    }

    // The formats chosen, in the order their files are saved.
    private List<DocumentFormatKind> Formats() =>
    [
        .. new[] { (Word, DocumentFormatKind.Word), (Pdf, DocumentFormatKind.Pdf), (Markdown, DocumentFormatKind.Markdown) }.Where(format => format.Item1).Select(format => format.Item2),
    ];

    // The linked values in link order, as one plan: text read as Markdown, tables and charts as blocks, answers with their sources.
    private (DocumentPlan Plan, Sensitivity? Sensitivity) Plan(IWidgetContext context, ISet<string> notes)
    {
        var queues = new Dictionary<string, Queue<object>>(StringComparer.Ordinal)
        {
            [Text.Id] = new(context.GetAll(Text).Where(value => value is not null).Cast<object>()),
            [Tables.Id] = new(context.GetAll(Tables).Where(value => value is not null).Cast<object>()),
            [Charts.Id] = new(context.GetAll(Charts).Where(value => value is not null).Cast<object>()),
            [Answers.Id] = new(context.GetAll(Answers).Where(value => value is not null).Cast<object>()),
        };
        var parts = new List<object>();
        foreach (var port in context.LinkOrder([Text, Tables, Charts, Answers]).Concat(queues.SelectMany(queue => Enumerable.Repeat(queue.Key, queue.Value.Count))))
        {
            if (queues.TryGetValue(port, out var queue) && queue.TryDequeue(out var value))
            {
                parts.Add(value);
            }
        }

        if (parts.Count == 0)
        {
            throw new WidgetException("Document Writer got nothing to write.", "Link text, a table, a chart or an answer to it.");
        }

        if (parts.Count > MaxParts)
        {
            throw new WidgetException($"Document Writer holds at most {MaxParts} linked values; {parts.Count} arrived.", "Join some texts first, or write two documents.");
        }

        var blocks = new List<DocumentBlock>();
        Sensitivity? sensitivity = null;
        foreach (var part in parts)
        {
            switch (part)
            {
                case string text:
                    var read = MarkdownBlocks.Parse(text);
                    blocks.AddRange(read.Blocks);
                    notes.UnionWith(read.LeftOut);
                    break;
                case Table table:
                    if (table.Rows.Count > TableBlock.MaxRows)
                    {
                        notes.Add($"rows after the first {TableBlock.MaxRows:N0} of \"{table.Name}\"");
                    }

                    blocks.Add(TableBlock.From(table));
                    sensitivity = Max(sensitivity, ArtifactJson.Highest(table));
                    break;
                case Chart chart:
                    blocks.Add(new ChartBlock(chart.Spec));
                    break;
                case Answer answer:
                    var said = MarkdownBlocks.Parse(answer.Text);
                    blocks.AddRange(said.Blocks);
                    notes.UnionWith(said.LeftOut);
                    if (IncludeCitations && answer.Citations.Count > 0)
                    {
                        blocks.Add(new ParagraphBlock([new TextRun("Sources") { Bold = true }]));
                        blocks.Add(new ListBlock(false, [.. answer.Citations.Select(citation => (IReadOnlyList<TextRun>)[new TextRun($"[{citation.Number}] {citation.Source}")])]));
                    }

                    break;
            }
        }

        if (blocks.Count > DocumentPlan.MaxBlocks)
        {
            notes.Add($"blocks after the first {DocumentPlan.MaxBlocks:N0}");
            blocks = blocks[..DocumentPlan.MaxBlocks];
        }

        return (new DocumentPlan(Title?.Trim() ?? string.Empty, blocks), sensitivity);
    }

    // One format's bytes: the artifact kept for this plan when there is one, else rendered and kept (DEC-092).
    private static async Task<byte[]> RenderAsync(
        IWidgetContext context, DocumentPlan plan, DocumentFormatKind format, string family, Sensitivity? sensitivity, ISet<string> notes, CancellationToken cancellationToken)
    {
        var draft = context.Run.Mode != RunMode.Final;
        var key = ArtifactKey.Create("document", RenderVersion, new JsonObject { ["format"] = Extension(format)[1..], ["draft"] = draft }, [plan.Hash()]);
        if (await context.Artifacts.TryGetAsync(key, cancellationToken) is { } kept)
        {
            try
            {
                await using var stream = await context.Artifacts.OpenReadAsync(kept, cancellationToken);
                using var copy = new MemoryStream();
                await stream.CopyToAsync(copy, cancellationToken);
                return copy.ToArray();
            }
            catch (FileNotFoundException)
            {
                // The file went with a sweep: render it again.
            }
        }

        byte[] bytes;
        if (format == DocumentFormatKind.Markdown)
        {
            bytes = Encoding.UTF8.GetBytes(MarkdownWriter.Write(plan));
        }
        else
        {
            var writer = context.Services.GetRequiredService<IDocumentWriter>();
            using var output = new MemoryStream();
            var changed = format == DocumentFormatKind.Word
                ? await writer.WriteDocxAsync(plan, output, cancellationToken)
                : await writer.WritePdfAsync(plan, output, cancellationToken);
            notes.UnionWith(changed);
            bytes = output.ToArray();
        }

        if (bytes.Length > MaxFileBytes)
        {
            throw new WidgetException(
                $"The {Extension(format)} file would be {bytes.Length / (1024 * 1024)} MB; Document Writer saves at most {MaxFileBytes / (1024 * 1024)} MB.",
                "Link fewer or smaller tables, or group their rows with Calculate first.");
        }

        var artifact = new ArtifactDraft(ArtifactFolder.Renders, ArtifactNames.Subject(family[(family.LastIndexOf('/') + 1)..], "document"), Extension(format)[1..], MediaType(format), bytes)
        {
            Key = key,
            Qualifier = draft ? "draft" : null,
            Sensitivity = sensitivity,
        };
        await context.Artifacts.PutAsync(artifact, cancellationToken);
        return bytes;
    }

    // The family's name: Save as without an extension a format writes, so "report.docx" and "report" name the same family.
    internal static string Family(string saveAs)
    {
        var (stem, extension) = StoreFileSaver.Split(saveAs);
        return extension.ToLowerInvariant() is ".docx" or ".pdf" or ".md" ? stem : saveAs;
    }

    private static string Extension(DocumentFormatKind format) => format switch
    {
        DocumentFormatKind.Word => ".docx",
        DocumentFormatKind.Pdf => ".pdf",
        _ => ".md",
    };

    private static string MediaType(DocumentFormatKind format) => format switch
    {
        DocumentFormatKind.Word => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        DocumentFormatKind.Pdf => "application/pdf",
        _ => "text/markdown",
    };

    private static Sensitivity? Max(Sensitivity? a, Sensitivity? b) => a is null ? b : b is null ? a : a > b ? a : b;
}

/// <summary>A file format Document Writer writes.</summary>
public enum DocumentFormatKind
{
    /// <summary>A Word document (.docx).</summary>
    Word,

    /// <summary>A PDF (.pdf).</summary>
    Pdf,

    /// <summary>Markdown (.md).</summary>
    Markdown,
}
