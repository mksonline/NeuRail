using System.Text;
using System.Text.Json.Nodes;
using NeuRail.Core.Descriptors;
using NeuRail.Widgets.Media.Shared;
using NeuRail.Core.Artifacts;
using NeuRail.Core.Data;
using NeuRail.Core.Rendering;
using NeuRail.Core.Runs;
using NeuRail.Core.Services;
using NeuRail.Core.Storyboards;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.Widgets.Media.Presentation;
using NeuRail.Widgets.Models;
using NeuRail.Widgets.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Media;

/// <summary>
/// Turns a storyboard written outside NeuRail (DEC-084, DEC-085) and the workbooks and pictures in a store folder into a
/// PowerPoint deck with speaker notes and a deck package (R3.4–R3.11). The storyboard comes from a file in the folder or
/// from the Storyboard text input; SOURCES and IMAGES name files in the folder. Every inference (a column guessed, a join
/// assumed) is a warning in the Issues tab and a decision in the Decisions tab; errors stop the run.
/// </summary>
[Widget(TypeId, "Presentation", WidgetCategories.Shape, PublishesResult = true, Icon = "Slideshow", Keywords = "powerpoint, pptx, slides, deck, storyboard", Version = 3, DraftProfile = "No handout; Redraw pictures kept as pictures",
    Description = "Builds a PowerPoint deck with charts and speaker notes from a storyboard and the workbooks in a store folder, kept in the workspace.")]
public sealed class PresentationWidget : OutputWidgetBase
{
    /// <summary>The widget's type id.</summary>
    public const string TypeId = "flowchemy.presentation";

    /// <summary>The largest storyboard file, in bytes.</summary>
    public const int MaxStoryboardBytes = 20 * 1024 * 1024;

    /// <summary>The version of the slide data: raise it when the same inputs give different tables.</summary>
    public const int DataVersion = 1;

    /// <summary>The largest picture, logo or template read from the folder, in bytes.</summary>
    public const int MaxPictureBytes = 20 * 1024 * 1024;

    /// <summary>The largest template, in bytes.</summary>
    public const int MaxTemplateBytes = 64 * 1024 * 1024;

    /// <summary>The largest deck saved, in bytes.</summary>
    public const int MaxDeckBytes = 200 * 1024 * 1024;

    private const string HandoutRole = ".handout";

    /// <summary>Storyboard text from another widget, instead of a storyboard file.</summary>
    [Input("Storyboard text", Required = false, Description = "The storyboard as text, such as a long text of Variables; leave the Storyboard file empty then.")]
    public Input<string> StoryboardText { get; } = new();

    /// <summary>The deck: where it was saved and its manifest (the <c>deck</c> data type).</summary>
    [Output("Deck", Description = "The saved deck and its manifest, for a video or narration widget, or as text for a model.")]
    public Output<DeckPackage> Deck { get; } = new();

    /// <summary>The saved deck's path.</summary>
    [Output("Deck file", Description = "The .pptx, kept in the workspace: link Save to Store to deliver it, or download it from the Step Inspector.")]
    public Output<FileLink> DeckFile { get; } = new();

    /// <summary>The handout PDF, kept in the workspace; unset in drafts and when Handout PDF is off.</summary>
    [Output("Handout", Description = "The handout PDF, kept in the workspace (final runs with Handout PDF on).")]
    public Output<FileLink> HandoutFile { get; } = new();

    /// <summary>The document store, as <c>$store:Name</c>.</summary>
    [Property("Store", Required = true, Editor = Editors.Store, Placeholder = "e.g. $store:Steering",
        Description = "The store with the workbooks, pictures and storyboard. The deck is kept in the workspace; link Save to Store to save it to a store.")]
    public string Store { get; set; } = string.Empty;

    /// <summary>The folder inside the store where SOURCES and IMAGES files are; empty for the top folder.</summary>
    [Property("Folder", Editor = Editors.Path, Placeholder = "e.g. Q3", Description = "The folder with the files the storyboard names; empty for the store's top folder.")]
    public string? Folder { get; set; }

    /// <summary>The storyboard file in <see cref="Folder"/>: .docx, .txt or .md.</summary>
    [Property("Storyboard", Editor = Editors.Path, Extensions = [".docx", ".txt", ".md"], Placeholder = "e.g. storyboard.docx", Description = "The storyboard file in the folder (.docx, .txt or .md), or link Storyboard text instead.")]
    public string? Storyboard { get; set; }

    /// <summary>The template (.potx or .pptx) in <see cref="Folder"/>; empty for the built-in one.</summary>
    [Property("Template", Editor = Editors.Path, Extensions = [".potx", ".pptx"], Placeholder = "e.g. corporate.potx", Description = "Your .potx or .pptx; empty for the built-in Clean corporate style.")]
    public string? Template { get; set; }

    /// <summary>A logo picture in <see cref="Folder"/>, shown on every slide unless the template has one.</summary>
    [Property("Logo", Editor = Editors.Path, Extensions = [".png", ".jpg", ".jpeg"], Placeholder = "e.g. company_logo.png")]
    public string? Logo { get; set; }

    /// <summary>The deck's file name, without a folder: the handout shares it (<c>steering-q3.pptx</c>, <c>steering-q3.handout.pdf</c>).</summary>
    [Property("File name", Placeholder = "e.g. steering-q3",
        Description = "The deck's file name, without a folder; the handout shares it. Empty: the storyboard's name, else the deck title.")]
    public string? FileName { get; set; }

    /// <summary>Whether to write a handout PDF of the slides with their notes.</summary>
    [Property("Handout PDF", Description = "A PDF with each slide's text and notes. Not in drafts.")]
    public bool Handout { get; set; } = true;

    /// <summary>
    /// The least sensitive the deck and everything kept for it can be (docs/SECURITY.md). Optional: the store's label and
    /// the columns' labels already apply by themselves (DEC-099); this only raises. Public sets no floor.
    /// </summary>
    [Property("Sensitivity floor", Group = PropertyGroup.Advanced,
        Description = "Optional: the store's label already applies. Raises the deck, its handout and its kept data to at least this label; Public sets no floor.")]
    public Sensitivity Floor { get; set; } = Sensitivity.Public;

    /// <summary>The saved assistant that writes missing notes and shortens long text; empty for rules only.</summary>
    [Property("Agent", Description = "An agent of the project whose model writes missing speaker notes and reads diagrams. Empty: notes come from rules and the data.")]
    public AgentRef Agent { get; set; }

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

        if (FileOutputs.Check(FileName, ".pptx") is { } name)
        {
            yield return name;
        }
    }

    /// <summary>How a Hub's agent must write a storyboard so it can be read: the labels of <c>docs/help/media-widgets.md</c>, without data, charts or pictures.</summary>
    internal const string StoryboardForm =
        "Write a storyboard as plain text and nothing else. Start with the line PRESENTATION, then the lines Title:, Audience:, Tone: and Language:. "
        + "Then one block per slide: a line \"SLIDE n \u2013 short name\", a line \"LAYOUT:\" with Title, Bullets, Section or Closing, a line \"KEY MESSAGE:\" of at most 12 words, "
        + "a line \"CONTENT:\" followed by up to 5 points that each start with \"- \" and have at most 12 words, and a line \"NOTES:\" followed by a line \"SAY:\" with 40 to 80 spoken words. "
        + "Write no DATA, CHART, IMAGE or OPEN ITEMS lines.";

    /// <summary>With a Hub: what its agent writes the storyboard about.</summary>
    [Property("Request", Editor = Editors.MultilineText, MaxLength = 4000, Placeholder = "e.g. Five slides on who works where, for the board.",
        Description = "With a Hub, and no storyboard file or text: what the deck is about. The Hub's agent writes the storyboard, without charts or pictures. Empty: the Hub's Brief.")]
    public string? Request { get; set; }

    /// <inheritdoc />
    protected override async Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        var stores = context.Services.GetRequiredService<IDocumentStores>();
        var store = StoreField.NameOf(Store)!;
        var folder = StoreField.Normalize(Folder);
        var loader = new WorkbookLoader(stores, context.Services.GetRequiredService<IWorkbookReader>(), store, folder);
        var findings = new DeckFindings(Overrides);
        var (text, pasted) = await ReadStoryboardAsync(context, loader, cancellationToken);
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

        await StopOnErrorsAsync(context, tables, findings, loader, cancellationToken);

        var pictures = await PicturesAsync(read.Document, pasted, loader, findings, cancellationToken);
        await StopOnErrorsAsync(context, tables, findings, loader, cancellationToken);
        var notes = new NotesWriter(context, Agent, read.Document, findings);
        var planned = await new DeckPlanner(read.Document, findings, notes).PlanAsync(tables.ToDictionary(entry => entry.Slide.Number, entry => entry.Table), pictures, cancellationToken);
        await StopOnErrorsAsync(context, tables, findings, loader, cancellationToken);

        var title = read.Document.Title ?? planned.FirstOrDefault()?.Plan.Title ?? "Presentation";
        var logo = string.IsNullOrWhiteSpace(Logo) ? null : await PictureAsync(loader, Logo.Trim(), 0, findings, cancellationToken);
        var (deck, written) = await WriteDeckAsync(context, loader, new DeckPlan(title, [.. planned.Select(slide => slide.Plan)]) { Logo = logo }, cancellationToken);
        foreach (var slide in written.Slides.Where(slide => slide.Closest))
        {
            var wanted = planned.First(entry => entry.Plan.Number == slide.Number).Plan.Layout;
            findings.Warning(slide.Number, IssueCodes.LayoutClosest, $"Slide {slide.Number}: the template has no \"{wanted}\" layout, so \"{slide.Layout}\" was used.", "Name a layout in your template after it, or change LAYOUT to one of the template's layouts.");
        }

        if (Handout && context.Run.Mode == RunMode.Draft)
        {
            findings.Info(0, IssueCodes.HandoutSkipped, "The handout PDF is made in final runs only, so this draft has none.", "Run the workflow as final to get the handout.");
        }

        await KeepAsync(context, tables, findings, loader, cancellationToken);
        findings.Report(context);
        var manifest = Manifest(read.Document, planned, written, findings);
        var subject = FileOutputs.Name(FileName, DefaultName(read.Document, title), ".pptx");
        // The step's label (its stores' and upstream steps', DEC-099), the columns' labels and the floor.
        var sensitivity = Label(Labels.Highest(context.Sensitivity, tables.Select(entry => ArtifactJson.Highest(entry.Table.Table)).Max()));

        // The deck and its handout are kept in the workspace and linked (DEC-099); Save to Store delivers them. A plan
        // preview keeps the package only.
        FileLink? deckFile = null;
        if (context.Run.Mode != RunMode.PlanPreview)
        {
            deckFile = await FileOutputs.KeepAsync(context, subject, subject, "deck", MediaTypes.Pptx, deck, sensitivity, cancellationToken);
            context.Set(DeckFile, deckFile);
            if (Handout && context.Run.Mode == RunMode.Final)
            {
                var handout = await HandoutAsync(context, title, planned, cancellationToken);
                if (await FileOutputs.TryKeepAsync(context, subject + HandoutRole, subject, "handout", MediaTypes.Pdf, handout, sensitivity, cancellationToken) is { } handoutFile)
                {
                    context.Set(HandoutFile, handoutFile);
                }
                else
                {
                    // The handout is extra: the deck stands without it.
                    context.ReportIssue(ValidationIssue.Warning(
                        IssueCodes.HandoutSkipped,
                        "The handout PDF was made but the workspace couldn't keep it, so the deck has no handout.",
                        "Ask an administrator to raise the limit on a file's size, or turn Handout PDF off."));
                }
            }
        }

        var pieces = await KeepDeckAsync(context, subject, manifest, planned, pictures, sensitivity, cancellationToken);
        var package = new DeckPackage(store, string.Empty, subject, manifest) { Pieces = pieces, File = deckFile, Sensitivity = sensitivity };
        context.Set(Deck, package);
        var count = $"{manifest.Slides.Count} slide{(manifest.Slides.Count == 1 ? string.Empty : "s")}";

        // A plan preview shows what would be built and saves nothing in the store (DEC-089).
        context.Publish((string)BuiltInDataTypes.DeckToText.Convert(package), deckFile is null ? $"Plan preview ({count}): no file made" : $"{deckFile.Name} ({count})");
    }

    // The handout (R3.10, plan §12 G8): each slide's title, text, chart and table, then its notes, through the PDF writer
    // Document Writer uses (standard fonts, vector charts); LibreOffice isn't needed.
    private static async Task<byte[]> HandoutAsync(IWidgetContext context, string title, List<PlannedSlide> planned, CancellationToken cancellationToken)
    {
        var blocks = new List<DocumentBlock>();
        foreach (var slide in planned)
        {
            blocks.Add(new HeadingBlock(1, [new TextRun($"{slide.Plan.Number}. {slide.Plan.Title}")]));
            blocks.AddRange(slide.Plan.Elements.Select(element => element.Block).OfType<DocumentBlock>());
            if (slide.Plan.Notes.Length > 0)
            {
                blocks.Add(new ParagraphBlock([new TextRun("Notes: " + slide.Plan.Notes)]));
            }
        }

        using var output = new MemoryStream();
        var leftOut = await context.Services.GetRequiredService<IDocumentWriter>().WritePdfAsync(new DocumentPlan(title, blocks), output, cancellationToken);
        if (leftOut.Count > 0)
        {
            context.ReportIssue(ValidationIssue.Warning(IssueCodes.ContentLeftOut, $"The handout leaves out {string.Join(", ", leftOut)}.", "PDFs show basic Latin text without most accents; the deck itself keeps them."));
        }

        return output.ToArray();
    }

    // Keeps what was found and reports the issues; the first error stops the run (Report throws).
    private async Task StopOnErrorsAsync(
        IWidgetContext context, List<(StoryboardSlide Slide, SlideTable Table)> tables, DeckFindings findings, WorkbookLoader loader, CancellationToken cancellationToken)
    {
        if (findings.HasErrors)
        {
            await KeepAsync(context, tables, findings, loader, cancellationToken);
            findings.Report(context);
        }
    }

    // The higher of a label and the floor; Public is no floor.
    private Sensitivity? Label(Sensitivity? found) =>
        Floor == Sensitivity.Public ? found : found is null || found < Floor ? Floor : found;

    // The deck's default file name: the storyboard file's name, else the deck's title.
    private string DefaultName(StoryboardDocument storyboard, string title) =>
        !string.IsNullOrWhiteSpace(Storyboard) ? System.IO.Path.GetFileNameWithoutExtension(Storyboard.Trim()) : storyboard.Title ?? title;

    // The pictures the slides' IMAGE lines name: an IMAGES file in the folder, else a picture pasted in the storyboard with that caption.
    private static async Task<Dictionary<string, DeckPicture>> PicturesAsync(
        StoryboardDocument storyboard, IReadOnlyList<StoryboardPicture> pasted, WorkbookLoader loader, DeckFindings findings, CancellationToken cancellationToken)
    {
        var pictures = new Dictionary<string, DeckPicture>(StringComparer.OrdinalIgnoreCase);
        foreach (var slide in storyboard.Slides)
        {
            foreach (var image in slide.Images.Where(image => !pictures.ContainsKey(image.Alias)))
            {
                DeckPicture? picture = null;
                if (storyboard.ImageFile(image.Alias) is { } file)
                {
                    picture = await PictureAsync(loader, file, slide.Number, findings, cancellationToken);
                }
                else if (pasted.FirstOrDefault(found => string.Equals(found.Caption, image.Alias, StringComparison.OrdinalIgnoreCase) && IsPicture(found.MediaType, found.Content.Span)) is { } found)
                {
                    picture = new DeckPicture(found.MediaType, found.Content);
                }
                else
                {
                    findings.Error(slide.Number, IssueCodes.SourceMissing, $"Slide {slide.Number}: IMAGE names \"{image.Alias}\", which isn't under IMAGES.", "Add it under IMAGES with its file name, or fix the short name.");
                }

                if (picture is not null)
                {
                    pictures[image.Alias] = picture;
                    if (image.Treatment == ImageTreatment.Redraw)
                    {
                        findings.Warning(slide.Number, IssueCodes.DiagramNotRead, $"Slide {slide.Number}: \"{image.Alias}\" is kept as a picture; redrawing it as shapes isn't available yet.", "Keep it as it is, or redraw it yourself and use the new picture.");
                    }
                }
            }
        }

        return pictures;
    }

    // A .png or .jpg in the folder, at most 20 MB.
    private static async Task<DeckPicture?> PictureAsync(WorkbookLoader loader, string file, int slide, DeckFindings findings, CancellationToken cancellationToken)
    {
        var mediaType = Path.GetExtension(file).ToLowerInvariant() switch
        {
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            _ => null,
        };
        if (mediaType is null)
        {
            findings.Error(slide, IssueCodes.SourceFileMissing, $"\"{file}\" isn't a .png or .jpg picture.", "Save the picture as .png or .jpg and name that file.");
            return null;
        }

        if (await loader.FindAsync(file, cancellationToken) is not { } path)
        {
            findings.Error(slide, IssueCodes.SourceFileMissing, $"The folder has no picture \"{file}\".", "Copy the picture into the widget's folder, or fix its file name.");
            return null;
        }

        using var copy = await loader.ReadAllAsync(path, MaxPictureBytes, cancellationToken);
        var content = copy.ToArray();
        if (!IsPicture(mediaType, content))
        {
            findings.Error(slide, IssueCodes.SourceFileMissing, $"\"{file}\" isn't a {(mediaType == "image/png" ? "PNG" : "JPEG")} picture inside.", "Open it and save it again as .png or .jpg.");
            return null;
        }

        return new DeckPicture(mediaType, content);
    }

    // Whether the bytes start as the media type says: PNG's signature, or JPEG's start-of-image marker.
    internal static bool IsPicture(string mediaType, ReadOnlySpan<byte> content) => mediaType switch
    {
        "image/png" => content.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]),
        "image/jpeg" => content.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]),
        _ => false,
    };

    // The .pptx bytes and what the writer placed where; the template comes from the folder when one is set.
    private async Task<(byte[] Deck, DeckWriteResult Written)> WriteDeckAsync(IWidgetContext context, WorkbookLoader loader, DeckPlan plan, CancellationToken cancellationToken)
    {
        MemoryStream? template = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(Template))
            {
                var name = Template.Trim();
                var path = await loader.FindAsync(name, cancellationToken)
                    ?? throw new WidgetException($"The folder has no template \"{name}\".", "Copy the template into the widget's folder, or clear Template to use the built-in style.");
                template = await loader.ReadAllAsync(path, MaxTemplateBytes, cancellationToken);
            }

            using var output = new MemoryStream();
            var written = await context.Services.GetRequiredService<IDeckWriter>().WriteAsync(plan, template, output, cancellationToken);
            if (output.Length > MaxDeckBytes)
            {
                throw new WidgetException($"The deck would be {output.Length / (1024 * 1024)} MB; Presentation saves at most {MaxDeckBytes / (1024 * 1024)} MB.", "Use smaller pictures, or fewer slides.");
            }

            return (output.ToArray(), written);
        }
        finally
        {
            if (template is not null)
            {
                await template.DisposeAsync();
            }
        }
    }

    // The manifest: the deck, each slide with its elements' bounds, and every warning (DEC-095).
    private static DeckManifest Manifest(StoryboardDocument storyboard, List<PlannedSlide> planned, DeckWriteResult written, DeckFindings findings)
    {
        var slides = new List<DeckSlide>(planned.Count);
        foreach (var entry in planned)
        {
            var bounds = written.Slides.FirstOrDefault(slide => slide.Number == entry.Plan.Number)?.Bounds;
            var layout = written.Slides.FirstOrDefault(slide => slide.Number == entry.Plan.Number)?.Layout ?? entry.Manifest.Layout;
            slides.Add(entry.Manifest with
            {
                Layout = layout,
                Elements = [.. entry.Manifest.Elements.Select(element => bounds is not null && bounds.TryGetValue(element.Id, out var box) ? element with { Bounds = box } : element)],
            });
        }

        var warnings = findings.Issues.Where(found => found.Issue.Severity != IssueSeverity.Error).Select(found => new DeckWarning(found.Slide, found.Issue.Code, found.Issue.Message)).ToList();
        var info = new DeckInfo(storyboard.Title ?? slides.FirstOrDefault()?.Title ?? "Presentation", storyboard.Language ?? "en", storyboard.Tone, written.Theme)
        {
            Audience = storyboard.Audience,
            KeyMessage = storyboard.KeyMessage,
        };
        return new DeckManifest(DeckManifest.CurrentVersion, info, slides, warnings);
    }

    // The package is kept as artifacts (DEC-086, DEC-088): the manifest, each chart's and table's rows and each picture
    // under Packages, named <subject>, <subject>.<data> and <subject>.<file>; the .pptx is the Deck file (DEC-099).
    private static async Task<IReadOnlyList<ArtifactRef>> KeepDeckAsync(
        IWidgetContext context, string subject, DeckManifest manifest, List<PlannedSlide> planned, Dictionary<string, DeckPicture> pictures,
        Sensitivity? sensitivity, CancellationToken cancellationToken)
    {
        var qualifier = context.Run.Mode == RunMode.Final ? null : "draft";
        var pieces = new List<ArtifactRef>();
        void Add(ArtifactRef? kept)
        {
            if (kept is not null)
            {
                pieces.Add(kept);
            }
        }

        Add(await context.Artifacts.PutAsync(ArtifactDraft.Json(ArtifactFolder.Packages, subject, "manifest", JsonNode.Parse(DeckManifestSerializer.Write(manifest))) with { Qualifier = qualifier, Sensitivity = sensitivity }, cancellationToken));
        foreach (var entry in planned)
        {
            foreach (var (element, value) in entry.Data)
            {
                var json = value switch
                {
                    ChartSpec spec => ArtifactJson.Chart(spec),
                    TableBlock table => new JsonObject
                    {
                        ["header"] = new JsonArray([.. table.Header.Select(name => (JsonNode?)JsonValue.Create(name))]),
                        ["rows"] = new JsonArray([.. table.Rows.Select(row => (JsonNode?)new JsonArray([.. row.Select(cell => (JsonNode?)JsonValue.Create(cell))]))]),
                    },
                    _ => null,
                };
                if (json is not null)
                {
                    var draft = ArtifactDraft.Json(ArtifactFolder.Packages, DeckPackage.PieceSubject(subject, DeckPlanner.DataName(entry.Plan.Number, element)), "data", json);
                    Add(await context.Artifacts.PutAsync(draft with { Qualifier = qualifier, Sensitivity = sensitivity }, cancellationToken));
                }
            }
        }

        foreach (var (alias, picture) in pictures)
        {
            var draft = new ArtifactDraft(ArtifactFolder.Packages, DeckPackage.PieceSubject(subject, DeckPlanner.AssetName(alias)), "asset", picture.MediaType, picture.Content.ToArray());
            Add(await context.Artifacts.PutAsync(draft with { Qualifier = qualifier, Sensitivity = sensitivity }, cancellationToken));
        }

        return pieces;
    }

    // The storyboard's text: from the input or the file, exactly one (FCH8003).
    private async Task<(string Text, IReadOnlyList<StoryboardPicture> Pictures)> ReadStoryboardAsync(IWidgetContext context, WorkbookLoader loader, CancellationToken cancellationToken)
    {
        var linked = context.Get(StoryboardText); // null when unlinked: IsLinked is for outputs only
        var hasFile = !string.IsNullOrWhiteSpace(Storyboard);

        // A storyboard that is ready is used as it is; only without one does the Hub's agent write it (R10.15).
        linked ??= hasFile ? null : (await MakeAsync(context, Request, StoryboardForm, cancellationToken))?.Text;
        if (hasFile == linked is not null)
        {
            var (message, recommendation) = hasFile
                ? ("Presentation got both a storyboard file and storyboard text.", "Clear the Storyboard file, or unlink Storyboard text.")
                : ("Presentation has no storyboard.", "Set Storyboard to a file in the folder, link storyboard text to it, or link a Hub and write a Request.");
            context.ReportIssue(ValidationIssue.Error(IssueCodes.StoryboardMissing, message, recommendation));
            throw new WidgetException(message, recommendation) { Code = IssueCodes.StoryboardMissing };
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
            throw new WidgetException(message, recommendation) { Code = IssueCodes.StoryboardMissing };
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
    private async Task KeepAsync(
        IWidgetContext context, List<(StoryboardSlide Slide, SlideTable Table)> tables, DeckFindings findings, WorkbookLoader loader, CancellationToken cancellationToken)
    {
        foreach (var (slide, table) in tables)
        {
            var key = ArtifactKey.Create("slide-table", DataVersion, new JsonObject { ["data"] = string.Join("\n", table.Sources), ["matchOn"] = slide.MatchOn }, loader.Hashes.Values.Order(StringComparer.Ordinal));
            await context.Artifacts.PutAsync(ArtifactDraft.Json(ArtifactFolder.Sources, SlideData.Subject(slide.Number), "table", ArtifactJson.Table(table.Table)) with
            {
                Key = key,
                Sensitivity = Label(Labels.Highest(context.Sensitivity, ArtifactJson.Highest(table.Table))),
            }, cancellationToken);
        }

        foreach (var (subject, inferences) in findings.Inferences)
        {
            await context.Artifacts.PutAsync(Inferences.Draft(subject, inferences) with { Sensitivity = Label(context.Sensitivity) }, cancellationToken);
        }
    }
}
