using System.Text;
using System.Text.Json.Nodes;
using NeuRail.Core.Artifacts;
using NeuRail.Core.Data;
using NeuRail.Core.Rendering;
using NeuRail.Core.Runs;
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
[Widget(TypeId, "Presentation", "Media", Icon = "Slideshow", DraftProfile = "No handout; Redraw pictures kept as pictures",
    Description = "Builds a PowerPoint deck with charts and speaker notes from a storyboard and the workbooks in a store folder.")]
public sealed class PresentationWidget : WidgetBase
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

    private const string HandoutExtension = ".handout.pdf";

    private const string PptxMediaType = "application/vnd.openxmlformats-officedocument.presentationml.presentation";

    /// <summary>Storyboard text from another widget, instead of a storyboard file.</summary>
    [Input("Storyboard text", Required = false, Description = "The storyboard as text, such as a Text Input's; leave the Storyboard file empty then.")]
    public Input<string> StoryboardText { get; } = new();

    /// <summary>The deck: where it was saved and its manifest (the <c>deck</c> data type).</summary>
    [Output("Deck", Description = "The saved deck and its manifest, for a video or narration widget, or as text for a model.")]
    public Output<DeckPackage> Deck { get; } = new();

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

    /// <summary>
    /// The least sensitive the deck and everything kept for it can be (docs/SECURITY.md): a deck from a Confidential store's
    /// files is masked in the Artifacts view only when this says so, since a store's label doesn't reach widgets. Public sets
    /// no floor; columns labelled higher still raise it.
    /// </summary>
    [Property("Sensitivity floor", Group = PropertyGroup.Advanced,
        Description = "The least sensitive the deck, its handout and its kept data can be. Use your store's label; Public sets no floor.")]
    public Sensitivity Floor { get; set; } = Sensitivity.Public;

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
        var notes = new NotesWriter(context, Assistant, read.Document, findings);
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
        Report(context, findings);
        var manifest = Manifest(read.Document, planned, written, findings);
        var family = Family(StoreField.Normalize(SaveAs));

        // Only the deck goes to the user's store; its package lives in the artifact area (DEC-088, SECURITY: stores never make folders).
        var deckPath = string.Empty;
        if (context.Run.Mode != RunMode.PlanPreview)
        {
            var handout = Handout && context.Run.Mode == RunMode.Final ? await HandoutAsync(context, title, planned, cancellationToken) : null;
            deckPath = (await StoreFileSaver.SaveFamilyAsync(stores, store, family, [(".pptx", deck)], IfExists, context.Run.Mode, cancellationToken))[0];
            if (handout is not null)
            {
                await SaveHandoutAsync(context, stores, store, deckPath, handout, Label(tables.Select(entry => ArtifactJson.Highest(entry.Table.Table)).Max()), cancellationToken);
            }
        }

        var subject = PackageSubject(deckPath.Length > 0 ? deckPath : family);
        var sensitivity = Label(tables.Select(entry => ArtifactJson.Highest(entry.Table.Table)).Max());
        await KeepDeckAsync(context, subject, deck, manifest, planned, pictures, sensitivity, cancellationToken);
        var package = new DeckPackage(store, deckPath, subject, manifest);
        context.Set(Deck, package);
        context.Set(SavedPath, deckPath);
        var count = $"{manifest.Slides.Count} slide{(manifest.Slides.Count == 1 ? string.Empty : "s")}";

        // A plan preview shows what would be built and saves nothing in the store (DEC-089).
        context.Publish((string)BuiltInDataTypes.DeckToText.Convert(package), deckPath.Length == 0 ? $"Plan preview ({count}): nothing saved" : $"{deckPath} ({count})");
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

    // The handout beside the saved deck, under its name. A store that refuses it (no .pdf files offered, or the name taken)
    // costs the handout, not the deck: FCH8205 says why.
    private static async Task SaveHandoutAsync(
        IWidgetContext context, IDocumentStores stores, string store, string deckPath, byte[] handout, Sensitivity? sensitivity, CancellationToken cancellationToken)
    {
        var stem = StoreFileSaver.Split(deckPath).Stem;
        try
        {
            await StoreFileSaver.SaveFamilyAsync(stores, store, stem, [(HandoutExtension, handout)], ExistingFile.Stop, RunMode.Final, cancellationToken);
            await context.Artifacts.PutAsync(new ArtifactDraft(ArtifactFolder.Renders, PackageSubject(deckPath), "handout", "application/pdf", handout) { Sensitivity = sensitivity }, cancellationToken);
        }
        catch (WidgetException exception)
        {
            context.ReportIssue(ValidationIssue.Warning(IssueCodes.HandoutSkipped, $"The deck was saved, but not its handout: {exception.Message}", "Let the store offer .pdf files, or turn Handout PDF off."));
        }
    }

    // Keeps what was found and reports the issues; the first error stops the run (Report throws).
    private async Task StopOnErrorsAsync(
        IWidgetContext context, List<(StoryboardSlide Slide, SlideTable Table)> tables, DeckFindings findings, WorkbookLoader loader, CancellationToken cancellationToken)
    {
        if (findings.HasErrors)
        {
            await KeepAsync(context, tables, findings, loader, cancellationToken);
            Report(context, findings);
        }
    }

    // The higher of a label and the floor; Public is no floor.
    private Sensitivity? Label(Sensitivity? found) =>
        Floor == Sensitivity.Public ? found : found is null || found < Floor ? Floor : found;

    // The package's artifact subject: the saved deck's file name, so two decks in one folder never share one.
    internal static string PackageSubject(string path)
    {
        var name = path[(path.LastIndexOf('/') + 1)..];
        var (stem, extension) = StoreFileSaver.Split(name);
        return ArtifactNames.Slug(extension.Equals(".pptx", StringComparison.OrdinalIgnoreCase) ? stem : name, 40, "deck");
    }

    // The deck's family name: Save as without .pptx.
    internal static string Family(string saveAs)
    {
        var (stem, extension) = StoreFileSaver.Split(saveAs);
        return extension.Equals(".pptx", StringComparison.OrdinalIgnoreCase) ? stem : saveAs;
    }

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

    // The deck and its package are kept as artifacts (DEC-086, DEC-088): the .pptx under Renders; the manifest, each
    // chart's and table's rows and each picture under Packages, named <subject>, <subject>.<data> and <subject>.<file>.
    private static async Task KeepDeckAsync(
        IWidgetContext context, string subject, byte[] deck, DeckManifest manifest, List<PlannedSlide> planned, Dictionary<string, DeckPicture> pictures,
        Sensitivity? sensitivity, CancellationToken cancellationToken)
    {
        var qualifier = context.Run.Mode == RunMode.Final ? null : "draft";
        await context.Artifacts.PutAsync(new ArtifactDraft(ArtifactFolder.Renders, subject, "pptx", PptxMediaType, deck) { Qualifier = qualifier, Sensitivity = sensitivity }, cancellationToken);
        await context.Artifacts.PutAsync(ArtifactDraft.Json(ArtifactFolder.Packages, subject, "manifest", JsonNode.Parse(DeckManifestSerializer.Write(manifest))) with { Qualifier = qualifier, Sensitivity = sensitivity }, cancellationToken);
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
                    await context.Artifacts.PutAsync(draft with { Qualifier = qualifier, Sensitivity = sensitivity }, cancellationToken);
                }
            }
        }

        foreach (var (alias, picture) in pictures)
        {
            var draft = new ArtifactDraft(ArtifactFolder.Packages, DeckPackage.PieceSubject(subject, DeckPlanner.AssetName(alias)), "asset", picture.MediaType, picture.Content.ToArray());
            await context.Artifacts.PutAsync(draft with { Qualifier = qualifier, Sensitivity = sensitivity }, cancellationToken);
        }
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
    private async Task KeepAsync(
        IWidgetContext context, List<(StoryboardSlide Slide, SlideTable Table)> tables, DeckFindings findings, WorkbookLoader loader, CancellationToken cancellationToken)
    {
        foreach (var (slide, table) in tables)
        {
            var key = ArtifactKey.Create("slide-table", DataVersion, new JsonObject { ["data"] = string.Join("\n", table.Sources), ["matchOn"] = slide.MatchOn }, loader.Hashes.Values.Order(StringComparer.Ordinal));
            await context.Artifacts.PutAsync(ArtifactDraft.Json(ArtifactFolder.Sources, SlideData.Subject(slide.Number), "table", ArtifactJson.Table(table.Table)) with
            {
                Key = key,
                Sensitivity = Label(ArtifactJson.Highest(table.Table)),
            }, cancellationToken);
        }

        foreach (var (subject, inferences) in findings.Inferences)
        {
            await context.Artifacts.PutAsync(Inferences.Draft(subject, inferences) with { Sensitivity = Label(null) }, cancellationToken);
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
}
