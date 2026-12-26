using System.Text.Json.Nodes;
using System.Text;
using NeuRail.Core.Artifacts;
using NeuRail.Core.Data;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Rendering;
using NeuRail.Core.Runs;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.Widgets.Models;
using NeuRail.Widgets.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Outputs;

/// <summary>
/// Writes a report (R3.3, DEC-094): Markdown text, tables, charts and answers with their sources, in the order they are
/// linked, become one <see cref="DocumentPlan"/>, written as Word (native charts with their data, through
/// <see cref="IDocumentWriter"/>), PDF (standard fonts, vector charts) and Markdown, one family of files kept in the
/// workspace and linked (<c>renewal-risks.docx</c>, <c>.pdf</c>, <c>.md</c>; DEC-099): Save to Store delivers them. Raw
/// HTML, images and links other than http, https and mailto are left out (FCH6009). Each file is keyed by the plan, so an
/// unchanged report isn't written again. A draft writes Markdown only; a plan preview links no file.
/// </summary>
[Widget(TypeId, "Document", WidgetCategories.Shape, PublishesResult = true, Icon = "Description", Keywords = "word, docx, pdf, markdown, report, export, document writer", Version = 2, DraftProfile = "Markdown only",
    Description = "Writes text, tables, charts and answers as a Word document, a PDF and Markdown, kept in the workspace. Link Save to Store to deliver them.")]
public sealed class DocumentWriterWidget : OutputWidgetBase
{
    /// <summary>The widget's type id.</summary>
    public const string TypeId = "flowchemy.document-writer";

    /// <summary>The largest file it writes, in bytes.</summary>
    public const int MaxFileBytes = 20 * 1024 * 1024;

    /// <summary>The most linked values one document holds.</summary>
    public const int MaxParts = 50;

    /// <summary>The version of the rendering: raise it when the writers render the same plan differently.</summary>
    public const int RenderVersion = 2;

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

    /// <summary>The Word document, kept in the workspace (DEC-099); unset when Word is off or in drafts.</summary>
    [Output("Word file", Description = "The .docx, kept in the workspace: link Save to Store to deliver it.")]
    public Output<FileLink> WordFile { get; } = new();

    /// <summary>The PDF, kept in the workspace; unset when PDF is off or in drafts.</summary>
    [Output("PDF file", Description = "The .pdf, kept in the workspace: link Save to Store to deliver it.")]
    public Output<FileLink> PdfFile { get; } = new();

    /// <summary>The Markdown file, kept in the workspace; unset when Markdown is off (drafts always write it).</summary>
    [Output("Markdown file", Description = "The .md, kept in the workspace: link Save to Store to deliver it.")]
    public Output<FileLink> MarkdownFile { get; } = new();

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
    [Property("Title", MaxLength = 200, Placeholder = "e.g. Renewal risks")]
    public string? Title { get; set; }

    /// <summary>Whether answers list their sources.</summary>
    [Property("Include citations", Description = "List each answer's sources under it.")]
    public bool IncludeCitations { get; set; } = true;

    /// <summary>The files' name, without a folder or an extension: each format adds its own.</summary>
    [Property("File name", Placeholder = "e.g. renewal-risks",
        Description = "The files' name without a folder or an extension; each format adds its own (.docx, .pdf, .md). Empty: the title.")]
    public string? FileName { get; set; }

    /// <inheritdoc />
    public override IEnumerable<ValidationIssue> Validate()
    {
        if (!Word && !Pdf && !Markdown)
        {
            yield return ValidationIssue.Error(IssueCodes.InvalidPropertyValue, "Choose at least one format.", "Turn on Word, PDF or Markdown.").AtPath("word");
        }

        if (FileOutputs.Check(FileName, ".docx", ".pdf", ".md") is { } name)
        {
            yield return name;
        }
    }

    /// <summary>With a Hub: what its agent writes for the document.</summary>
    [Property("Request", Editor = Editors.MultilineText, MaxLength = 4000, Placeholder = "e.g. A one-page summary of who works where, for new hires.",
        Description = "With a Hub: what to write. The Hub's agent writes it, in Markdown, and it comes first in the document. Empty: the Hub's Brief.")]
    public string? Request { get; set; }

    /// <inheritdoc />
    protected override async Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        var notes = new SortedSet<string>(StringComparer.Ordinal);

        // A Hub's agent writes the text (R10.15); what is linked beside it is written as it is, with no model.
        var written = await MakeAsync(context, Request, "Write it in Markdown, with headings where they help.", cancellationToken, notesInText: true);
        var (plan, sensitivity) = Plan(context, notes, written);
        var formats = new QualityProfile<IReadOnlyList<DocumentFormatKind>>([DocumentFormatKind.Markdown], Formats()).For(context.Run.Mode);
        var family = FileOutputs.Name(FileName, string.IsNullOrWhiteSpace(Title) ? "document" : Title, ".docx", ".pdf", ".md");
        var files = new List<(DocumentFormatKind Format, byte[] Content, ArtifactRef? Kept)>(formats.Count);
        foreach (var format in formats)
        {
            var (content, kept) = await RenderAsync(context, plan, format, family, sensitivity, notes, cancellationToken);
            files.Add((format, content, kept));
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
            // A plan preview shows what would be written and links no file (DEC-089).
            context.Publish(Encoding.UTF8.GetString(files[0].Content), "Plan preview: no file made");
            return;
        }

        // Each format's file is kept in the workspace and linked (DEC-099); Save to Store delivers them.
        var names = new List<string>(files.Count);
        foreach (var (format, _, kept) in files)
        {
            if (kept is null)
            {
                var message = $"\"{family}{Extension(format)}\" was made but the workspace couldn't keep it: it may be over the artifact size cap or the run's budget.";
                const string recommendation = "Ask an administrator to raise the limit on a file's size, or link less content.";
                context.ReportIssue(ValidationIssue.Error(IssueCodes.FileNotKept, message, recommendation));
                throw new WidgetException(message, recommendation) { Code = IssueCodes.FileNotKept };
            }

            var link = new FileLink(FileLink.NameOf(kept), kept) { Family = family };
            context.Set(format switch { DocumentFormatKind.Word => WordFile, DocumentFormatKind.Pdf => PdfFile, _ => MarkdownFile }, link);
            names.Add(link.Name);
        }

        var markdown = files.FirstOrDefault(file => file.Format == DocumentFormatKind.Markdown).Content ?? Encoding.UTF8.GetBytes(MarkdownWriter.Write(plan));
        context.Publish(Encoding.UTF8.GetString(markdown), string.Join(", ", names));
    }

    // The formats chosen, in the order their files are saved.
    private List<DocumentFormatKind> Formats() =>
    [
        .. new[] { (Word, DocumentFormatKind.Word), (Pdf, DocumentFormatKind.Pdf), (Markdown, DocumentFormatKind.Markdown) }.Where(format => format.Item1).Select(format => format.Item2),
    ];

    // The linked values in link order, as one plan: text read as Markdown, tables and charts as blocks, answers with their sources.
    private (DocumentPlan Plan, Sensitivity? Sensitivity) Plan(IWidgetContext context, ISet<string> notes, Answer? written)
    {
        var queues = new Dictionary<string, Queue<object>>(StringComparer.Ordinal)
        {
            [Text.Id] = new(context.GetAll(Text).Where(value => value is not null).Cast<object>()),
            [Tables.Id] = new(context.GetAll(Tables).Where(value => value is not null).Cast<object>()),
            [Charts.Id] = new(context.GetAll(Charts).Where(value => value is not null).Cast<object>()),
            [Answers.Id] = new(context.GetAll(Answers).Where(value => value is not null).Cast<object>()),
        };
        var parts = new List<object>();
        if (written is not null)
        {
            parts.Add(written);
        }

        foreach (var port in context.LinkOrder([Text, Tables, Charts, Answers]).Concat(queues.SelectMany(queue => Enumerable.Repeat(queue.Key, queue.Value.Count))))
        {
            if (queues.TryGetValue(port, out var queue) && queue.TryDequeue(out var value))
            {
                parts.Add(value);
            }
        }

        if (parts.Count == 0)
        {
            throw new WidgetException("Document got nothing to write.", "Link text, a table, a chart or an answer to it, or link a Hub and write a Request.");
        }

        if (parts.Count > MaxParts)
        {
            throw new WidgetException($"Document holds at most {MaxParts} linked values; {parts.Count} arrived.", "Join some texts first, or write two documents.");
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

    // One format's bytes and kept file: the one kept for this plan when there is one, else rendered and kept as a Files
    // artifact (DEC-092, DEC-099); the kept file is null when the workspace declined it.
    private static async Task<(byte[] Content, ArtifactRef? Kept)> RenderAsync(
        IWidgetContext context, DocumentPlan plan, DocumentFormatKind format, string family, Sensitivity? sensitivity, ISet<string> notes, CancellationToken cancellationToken)
    {
        var draft = context.Run.Mode != RunMode.Final;
        // The name is part of the key: a reused file keeps the name it was kept under.
        var key = ArtifactKey.Create("document", RenderVersion, new JsonObject { ["format"] = Extension(format)[1..], ["draft"] = draft, ["name"] = family }, [plan.Hash()]);
        if (await context.Artifacts.TryGetAsync(key, cancellationToken) is { } kept
            && await BoundedRead.ReadKeptAsync(context.Artifacts, kept, Array.MaxLength, cancellationToken) is { } reused)
        {
            return (reused, kept); // a file gone with a sweep is rendered again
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
                $"The {Extension(format)} file would be {bytes.Length / (1024 * 1024)} MB; Document saves at most {MaxFileBytes / (1024 * 1024)} MB.",
                "Link fewer or smaller tables, or group their rows with Calculate first.");
        }

        if (context.Run.Mode == RunMode.PlanPreview)
        {
            return (bytes, null); // a plan preview makes no file (DEC-089)
        }

        var artifact = new ArtifactDraft(ArtifactFolder.Files, family, Extension(format)[1..], MediaType(format), bytes)
        {
            Key = key,
            Qualifier = draft ? "draft" : null,
            Sensitivity = sensitivity,
        };
        return (bytes, await context.Artifacts.PutAsync(artifact, cancellationToken));
    }

    private static string Extension(DocumentFormatKind format) => format switch
    {
        DocumentFormatKind.Word => ".docx",
        DocumentFormatKind.Pdf => ".pdf",
        _ => ".md",
    };

    private static string MediaType(DocumentFormatKind format) => format switch
    {
        DocumentFormatKind.Word => MediaTypes.Docx,
        DocumentFormatKind.Pdf => MediaTypes.Pdf,
        _ => MediaTypes.Markdown,
    };

    private static Sensitivity? Max(Sensitivity? a, Sensitivity? b) => Labels.Highest(a, b);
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
