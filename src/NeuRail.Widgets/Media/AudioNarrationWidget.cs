using System.Text;
using NeuRail.Core.Artifacts;
using NeuRail.Core.Data;
using NeuRail.Core.Runs;
using NeuRail.Core.Services;
using NeuRail.Core.Storyboards;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.Widgets.Media.Narration;
using NeuRail.Widgets.Media.Shared;
using NeuRail.Widgets.Shared;
using NeuRail.Widgets.Stores;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Media;

/// <summary>
/// Turns a deck package from Presentation, or any document, into an MP3 narration with a chapter per slide or heading
/// (R3.13, M13.3): As written, Narrated or Summary; documents cleaned up for listening, with tables, figures and code
/// spoken as short descriptions; voice per line and audio per chapter kept, so a change re-says and re-encodes only what
/// changed (R3.25); ID3 title, author and chapter markers; an optional transcript. Rules by default; an optional
/// assistant rewrites or condenses documents, and its answers are frozen.
/// </summary>
[Widget(TypeId, "Audio Narration", "Media", Icon = "RecordVoiceOver", DraftProfile = "22 kHz mono, local voice, no music, sampled chapters",
    Description = "Makes an MP3 with chapters from a deck package or a document: read as written, narrated, or summarized.")]
[Requires("ffmpeg", Purpose = "Encodes the MP3.", Alternative = "Install FFmpeg (with the LAME MP3 encoder) on the server and put it on the PATH.")]
[Requires("flite", Optional = true, Purpose = "The local voice.", Alternative = "Choose an OpenAI-compatible speech credential as the Voice source.")]
public sealed class AudioNarrationWidget : WidgetBase
{
    /// <summary>The widget's type id.</summary>
    public const string TypeId = "flowchemy.audio-narration";

    /// <summary>The largest document read, in bytes (64 MB).</summary>
    public const int MaxDocumentBytes = 64 * 1024 * 1024;

    /// <summary>The most characters a narration says (about two hours).</summary>
    public const int MaxSpokenCharacters = 120_000;

    /// <summary>The document types Audio Narration reads.</summary>
    public static readonly IReadOnlyList<string> DocumentTypes = [".pdf", ".docx", ".pptx", ".txt", ".md", ".html", ".htm"];

    private const string AudioExtension = ".mp3";
    private const string TranscriptExtension = ".transcript.md";

    /// <summary>The deck package from Presentation; leave it unlinked to narrate a Document instead.</summary>
    [Input("Deck", Required = false, Description = "The deck package from Presentation's Deck output; or leave it unlinked and set a Document.")]
    public Input<DeckPackage> Deck { get; } = new();

    /// <summary>The saved MP3's path.</summary>
    [Output("Path", Description = "The path of the saved .mp3 inside the store.")]
    public Output<string> SavedPath { get; } = new();

    /// <summary>The transcript as Markdown.</summary>
    [Output("Transcript", Description = "The transcript as Markdown: each chapter with its start time and text.")]
    public Output<string> TranscriptText { get; } = new();

    /// <summary>The MP3 kept in the workspace: its artifact id (the owner's 2026-12-20 direction: outputs live in the workspace first).</summary>
    [Output("Audio link", Description = "The MP3 kept in the workspace (see the Artifacts view): its artifact id. Empty when it couldn't be kept.")]
    public Output<string> AudioLink { get; } = new();

    /// <summary>The transcript kept in the workspace: its artifact id.</summary>
    [Output("Transcript link", Description = "The transcript kept in the workspace (see the Artifacts view): its artifact id. Empty when it couldn't be kept.")]
    public Output<string> TranscriptLink { get; } = new();

    /// <summary>The document store, as <c>$store:Name</c>; empty for the deck's store.</summary>
    [Property("Store", Editor = Editors.Store, Placeholder = "The deck's store",
        Description = "The store with the document, notes and music; the MP3 is saved here. Empty: the deck's store.")]
    public string? Store { get; set; }

    /// <summary>The document to narrate when no deck is linked.</summary>
    [Property("Document", Editor = Editors.Path, Placeholder = "e.g. Reports/report.pdf",
        Description = "A PDF, Word, PowerPoint, text, Markdown or web page file to narrate when no deck is linked.")]
    public string? Document { get; set; }

    /// <summary>Narration notes: a NARRATION storyboard (.txt, .md or .docx).</summary>
    [Property("Narration notes", Editor = Editors.Path, Placeholder = "e.g. Reports/notes.txt",
        Description = "Optional NARRATION notes: Audience, Skip, Say it like this, End with, Author, Language.")]
    public string? NarrationNotes { get; set; }

    /// <summary>The voice's gender.</summary>
    [Property("Voice", Description = "A female or male voice; the exact voice depends on the voice source and the language.")]
    public VoiceGender Voice { get; set; } = VoiceGender.Female;

    /// <summary>An OpenAI-compatible speech credential; empty for the local voice.</summary>
    [Property("Voice source", Description = "Empty: the local voice (Flite). Or an OpenAI-compatible credential with a speech endpoint; Confidential text needs a local one.")]
    public CredentialRef VoiceSource { get; set; }

    /// <summary>How closely the narration follows the text.</summary>
    [Property("Mode", Description = "As written reads the text; Narrated makes it natural speech (an introduction and links for a deck); Summary gives a shorter overview.")]
    public NarrationMode Mode { get; set; } = NarrationMode.Narrated;

    /// <summary>The part to narrate, such as <c>slides 3-6</c>, <c>pages 1-10</c> or <c>chapters 2, 4</c>.</summary>
    [Property("Part to narrate", Placeholder = "Everything", Description = "Slides, pages or chapters, such as \"slides 3-6\", \"pages 1-10\" or \"chapters 2, 4\". Empty: everything.")]
    public string? Range { get; set; }

    /// <summary>The narration's target length in minutes; empty for the natural pace.</summary>
    [Property("Target minutes", Min = 0.5, Max = 60, Placeholder = "Natural pace",
        Description = "Summary is sized to it; every mode changes the speaking rate within ±10 % to come near it.")]
    public double? TargetMinutes { get; set; }

    /// <summary>Whether to save a transcript beside the MP3.</summary>
    [Property("Transcript", Description = "Saves a .transcript.md beside the MP3.")]
    public bool Transcript { get; set; }

    /// <summary>Background music in the store: .mp3, .wav or .m4a.</summary>
    [Property("Music", Editor = Editors.Path, Placeholder = "e.g. Music/calm.mp3", Description = "Optional background music (.mp3, .wav or .m4a), looped about 18 dB under the voice, with fades. Not in drafts.")]
    public string? Music { get; set; }

    /// <summary>An assistant that rewrites (Narrated) or condenses (Summary) documents; empty for rules only.</summary>
    [Property("Assistant", Description = "Optional: a saved assistant that rewrites a document for listening (Narrated) or condenses it (Summary). Empty: rules only, offline. Decks don't use it.")]
    public AssistantRef Assistant { get; set; }

    /// <summary>The MP3's path in the store; empty for the input's name with <c>.narration.mp3</c>.</summary>
    [Property("Save as", Editor = Editors.Path, Placeholder = "e.g. Decks/steering-q3.narration.mp3",
        Description = "The MP3's name; the transcript shares it. Empty: the deck's or document's name with .narration.mp3.")]
    public string? SaveAs { get; set; }

    /// <summary>What to do when the MP3's name is taken.</summary>
    [Property("If the file exists", Description = "A file is never overwritten: add a number to the names, or stop with an error.")]
    public ExistingFile IfExists { get; set; } = ExistingFile.AddNumber;

    /// <summary>The least sensitive the narration and everything kept for it can be; Confidential keeps the words local.</summary>
    [Property("Sensitivity floor", Group = PropertyGroup.Advanced,
        Description = "The least sensitive the narration and its clips can be. Confidential keeps the words on a local voice and away from the assistant. Public sets no floor.")]
    public Sensitivity Floor { get; set; } = Sensitivity.Public;

    /// <inheritdoc />
    public override IEnumerable<ValidationIssue> Validate()
    {
        if (StoreField.Check(Store, "store") is { } issue)
        {
            yield return issue;
        }

        foreach (var (value, path, extensions) in new[]
        {
            (Document, "document", DocumentTypes),
            (NarrationNotes, "narrationNotes", [".txt", ".md", ".docx"]),
            (Music, "music", [".mp3", ".wav", ".m4a"]),
        })
        {
            if (!string.IsNullOrWhiteSpace(value) && !extensions.Contains(Path.GetExtension(value.Trim()).ToLowerInvariant()))
            {
                yield return ValidationIssue.Error(IssueCodes.InvalidPropertyValue, $"\"{value.Trim()}\" isn't a {string.Join(", ", extensions)} file.", $"Pick a {string.Join(" or ", extensions)} file.").AtPath(path);
            }
        }

        if (!NarrationRange.TryParse(Range, out _))
        {
            yield return ValidationIssue.Error(IssueCodes.InvalidPropertyValue, $"\"{Range!.Trim()}\" isn't a part to narrate.", "Write slides, pages or chapters and numbers, such as \"slides 3-6\", \"pages 1-10\" or \"chapters 2, 4\".").AtPath("range");
        }

        if (TargetMinutes is { } minutes && (double.IsNaN(minutes) || minutes < 0.5 || minutes > VideoInstructions.MaxMinutes))
        {
            yield return ValidationIssue.Error(IssueCodes.InvalidPropertyValue, "Target minutes is between 0.5 and 60.", "Set a length between 0.5 and 60 minutes, or leave it empty for the natural pace.").AtPath("targetMinutes");
        }

        var saveAs = StoreField.Normalize(SaveAs);
        if (saveAs.Length > 0 && Path.GetExtension(saveAs).Length > 0 && !saveAs.EndsWith(AudioExtension, StringComparison.OrdinalIgnoreCase))
        {
            yield return ValidationIssue.Error(IssueCodes.InvalidPropertyValue, "\"Save as\" names an .mp3 file.", "End the name in .mp3, or leave the extension out.").AtPath("saveAs");
        }
    }

    /// <inheritdoc />
    protected override async Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        var mode = context.Run.Mode;
        var deck = context.Get(Deck); // null when unlinked: IsLinked is for outputs only
        var hasDocument = !string.IsNullOrWhiteSpace(Document);
        var findings = new DeckFindings([]);
        if ((deck is null) == !hasDocument)
        {
            var (message, recommendation) = deck is null
                ? ("Audio Narration has nothing to narrate: no deck is linked and no Document is set.", "Link Presentation's Deck output, or set a Document.")
                : ("Audio Narration got both a deck and a Document.", "Unlink the deck, or clear the Document.");
            context.ReportIssue(ValidationIssue.Error(IssueCodes.NarrationInputMissing, message, recommendation));
            throw new WidgetException(message, recommendation);
        }

        var store = StoreField.NameOf(Store) ?? deck?.Store
            ?? throw new WidgetException("Audio Narration doesn't know which store holds the document.", "Set the Store.");
        var stores = context.Services.GetRequiredService<IDocumentStores>();
        var sensitivity = LabelOf(context, deck);
        var notes = await ReadNotesAsync(context, stores, store, findings, cancellationToken);
        var language = notes.Language ?? deck?.Manifest.Deck.Language ?? "en";
        NarrationRange.TryParse(Range, out var range);

        // Plan: the script, the same for script previews, drafts and finals (DEC-089).
        var script = deck is not null
            ? DeckScript(deck, range, language, notes, findings)
            : await DocumentScriptAsync(context, stores, store, range, language, notes, findings, sensitivity, cancellationToken);
        script = Finish(script, notes, findings);
        if (script.Chapters.Sum(chapter => chapter.Lines.Sum(line => line.Spoken.Length)) > MaxSpokenCharacters)
        {
            findings.Error(0, IssueCodes.NarrationDocumentUnreadable, $"The narration would say more than {MaxSpokenCharacters:N0} characters (about two hours).", "Narrate a part with Part to narrate, or choose Summary.");
        }

        await StopOnErrorsAsync(findings, context);
        var targetSec = TargetMinutes * 60;
        var estimatedAt1 = script.Chapters.Select((chapter, index) => ChapterAudio.Estimate(chapter, index == 0, 1)).Sum();
        var pauses = script.Chapters.Select((chapter, index) => ChapterAudio.Estimate(chapter, index == 0, double.PositiveInfinity)).Sum();
        var rate = SpeechPace.Rate(estimatedAt1 - pauses, pauses, targetSec);
        var chosen = mode == RunMode.Draft ? Sample(context, script, findings) : script.Chapters;
        var leftOut = script.Chapters.Where(chapter => !chosen.Contains(chapter)).ToList();
        var family = Family(deck);

        if (mode == RunMode.PlanPreview)
        {
            // A script preview: the transcript with estimated times; no voice, nothing saved (DEC-089).
            var preview = TranscriptWriter.Write(script, chosen, Starts(chosen.Select((chapter, index) => ChapterAudio.Estimate(chapter, index == 0, rate)).ToList()), estimated: true, leftOut);
            var keptScript = await context.Artifacts.PutAsync(ArtifactDraft.Text(ArtifactFolder.Renders, "narration", "script", preview, "text/markdown") with { Sensitivity = sensitivity }, cancellationToken);
            findings.Report(context);
            context.Set(SavedPath, string.Empty);
            context.Set(TranscriptText, preview);
            context.Set(AudioLink, string.Empty);
            context.Set(TranscriptLink, keptScript?.Id ?? string.Empty);
            context.Publish(preview, $"Script preview ({chosen.Count} chapters): nothing saved");
            return;
        }

        // FFmpeg with an MP3 encoder first, so a server that can't encode fails before any voice is made.
        var encoder = context.Services.GetRequiredService<IAudioEncoder>();
        var status = await encoder.CheckAsync(cancellationToken);
        if (!status.Found)
        {
            findings.Error(0, IssueCodes.FfmpegMissing, "FFmpeg isn't installed on this server, so Audio Narration can't make the MP3.", "Install FFmpeg on the server and put it on the PATH; the Environment page shows what was found.");
        }
        else if (!status.Ready)
        {
            findings.Error(0, IssueCodes.Mp3EncoderMissing, "This server's FFmpeg has no MP3 encoder.", "Install an FFmpeg build with the LAME MP3 encoder (libmp3lame).");
        }

        await StopOnErrorsAsync(findings, context);
        var music = mode == RunMode.Final ? await MediaFiles.ReadMusicAsync(stores, store, Music, findings, "narration", cancellationToken) : null;

        var voices = new VoiceStage(context, findings, sensitivity, "Audio Narration", deck is null ? "document" : "deck");
        var source = VoiceSource.IsEmpty ? SpeechSource.Local : new SpeechSource(VoiceSource);
        await voices.ChooseAsync(source, Voice, language, mode == RunMode.Draft, cancellationToken);
        await StopOnErrorsAsync(findings, context);

        // Audio per chapter, kept; joined frame by frame without re-encoding (R3.25).
        var format = mode == RunMode.Final ? Mp3Format.Final : Mp3Format.Draft;
        var audio = new ChapterAudio(context, encoder, voices, sensitivity);
        var parts = new List<ReadOnlyMemory<byte>>(chosen.Count);
        for (var index = 0; index < chosen.Count; index++)
        {
            parts.Add(await audio.ChapterAsync(chosen[index], index == 0, notes.Pronunciations, rate, language, format, cancellationToken));
        }

        var (joined, pieces) = Mp3File.Join(parts);
        var starts = Starts([.. pieces.Select(piece => piece.Duration.TotalSeconds)]);
        var length = joined.Duration.TotalSeconds;
        if (mode == RunMode.Final && SpeechPace.Missed(length, targetSec))
        {
            findings.Warning(0, IssueCodes.LengthMissed, $"The narration is {TranscriptWriter.Clock(length)} long, not the {TranscriptWriter.Clock(targetSec!.Value)} asked for, even at {rate:0.##}× the natural pace.", Mode == NarrationMode.Summary ? "Change Target minutes, or narrate a part." : "Choose Summary to shorten it, or change Target minutes.");
        }

        var frames = joined.Frames;
        if (music is { } found)
        {
            frames = await MixAsync(context, encoder, joined, found, format, cancellationToken) ?? frames;
        }

        var chapters = chosen.Select((chapter, index) => new Id3Chapter(chapter.Title, TimeSpan.FromSeconds(starts[index]), TimeSpan.FromSeconds(index + 1 < starts.Count ? starts[index + 1] : length))).ToList();
        var tag = Id3Writer.Write(script.Title, script.Author, chapters);
        var file = new byte[tag.Length + frames.Length];
        tag.CopyTo(file, 0);
        frames.Span.CopyTo(file.AsSpan(tag.Length));

        // The MP3 and the transcript are kept in the workspace first, and their links are outputs; saving to a store
        // stays in the one StoreFileSaver call below until a Save to Store for files replaces it (owner, 2026-12-20).
        var transcript = TranscriptWriter.Write(script, chosen, starts, estimated: false, leftOut);
        var qualifier = mode == RunMode.Final ? null : "draft";
        var keptAudio = await context.Artifacts.PutAsync(new ArtifactDraft(ArtifactFolder.Renders, "narration", "audio", "audio/mpeg", file) { Qualifier = qualifier, Sensitivity = sensitivity }, cancellationToken);
        var keptTranscript = await context.Artifacts.PutAsync(ArtifactDraft.Text(ArtifactFolder.Renders, "narration", "transcript", transcript, "text/markdown") with { Qualifier = qualifier, Sensitivity = sensitivity }, cancellationToken);
        if (keptAudio is null)
        {
            context.RaiseTrace(TraceEntry.Create(TraceKind.Warning, "The MP3 couldn't be kept in the workspace (over the artifact size limit or the run's budget), so Audio link is empty; the store copy is saved."));
        }
        findings.Report(context);
        if (leftOut.Count > 0)
        {
            context.RaiseTrace(TraceEntry.Create(TraceKind.Decision, $"This draft narrates {chosen.Count} of {script.Chapters.Count} chapters; left out: {string.Join(", ", leftOut.Take(10).Select(chapter => chapter.Number))}."));
        }

        context.RaiseTrace(TraceEntry.Create(TraceKind.Decision, $"Voice ({voices.Engine?.Name}): {voices.CharactersSent} characters sent for {voices.ClipsMade} lines, {voices.ClipsReused} lines reused. Encoded {audio.Encoded} of {chosen.Count} chapters; the rest were reused."));

        var files = new List<(string Extension, byte[] Content)> { (AudioExtension, file) };
        if (Transcript)
        {
            files.Add((TranscriptExtension, Encoding.UTF8.GetBytes(transcript)));
        }

        var paths = await StoreFileSaver.SaveFamilyAsync(stores, store, family, files, IfExists, mode, cancellationToken);
        context.Set(SavedPath, paths[0]);
        context.Set(TranscriptText, transcript);
        context.Set(AudioLink, keptAudio?.Id ?? string.Empty);
        context.Set(TranscriptLink, keptTranscript?.Id ?? string.Empty);
        context.Publish(transcript, $"{string.Join(", ", paths)} ({chosen.Count} chapters, {TranscriptWriter.Clock(length)})");
    }

    /// <summary>The family's path in the store: Save as without <c>.mp3</c>, or the input's name with <c>.narration</c>.</summary>
    /// <param name="deck">The deck, or null for the Document.</param>
    /// <returns>The family's stem.</returns>
    internal string Family(DeckPackage? deck)
    {
        var saveAs = StoreField.Normalize(SaveAs);
        if (saveAs.Length > 0)
        {
            var (stem, extension) = StoreFileSaver.Split(saveAs);
            return extension.Equals(AudioExtension, StringComparison.OrdinalIgnoreCase) ? stem : saveAs;
        }

        if (deck is null)
        {
            return StoreFileSaver.Split(StoreField.Normalize(Document)).Stem + ".narration";
        }

        var deckPath = StoreField.Normalize(deck.DeckPath);
        return (deckPath.Length > 0 ? StoreFileSaver.Split(deckPath).Stem : deck.Subject) + ".narration";
    }

    // Each chapter's start: the sum of the lengths before it.
    private static List<double> Starts(IReadOnlyList<double> lengths)
    {
        var starts = new List<double>(lengths.Count);
        var at = 0.0;
        foreach (var length in lengths)
        {
            starts.Add(Math.Round(at, 3));
            at += length;
        }

        return starts;
    }

    // The words' label: a deck's from its kept pieces (unknown counts as Confidential, as in Doodle Video), raised by the floor.
    private Sensitivity? LabelOf(IWidgetContext context, DeckPackage? deck)
    {
        Sensitivity? found = null;
        if (deck is not null)
        {
            var known = deck.Pieces.Any(piece => piece.Kind == "manifest" && string.Equals(piece.Subject, deck.Subject, StringComparison.Ordinal));
            found = known ? deck.Pieces.Select(piece => piece.Sensitivity).Max() : Core.Data.Sensitivity.Confidential;
            if (!known)
            {
                context.RaiseTrace(TraceEntry.Create(TraceKind.Decision, "The deck package wasn't kept, so its label is unknown: the narration treats the deck as Confidential."));
            }
        }

        return Floor == Core.Data.Sensitivity.Public ? found : found is null || found < Floor ? Floor : found;
    }

    // A deck's script: the slides in Part to narrate, a chapter each.
    private NarrationScript DeckScript(DeckPackage deck, NarrationRange? range, string language, NarrationNotes notes, DeckFindings findings)
    {
        var slides = deck.Manifest.Slides.ToList();
        if (range is { Unit: RangeUnit.Pages })
        {
            findings.Warning(0, IssueCodes.NarrationRangeOutside, "A deck has slides, not pages, so Part to narrate is read as slides.", "Write \"slides\" instead of \"pages\".");
        }

        if (range is not null)
        {
            var kept = slides.Where((slide, index) => range.Contains(range.Unit == RangeUnit.Chapters ? index + 1 : slide.Number)).ToList();
            Outside(range, range.Unit == RangeUnit.Chapters ? Enumerable.Range(1, slides.Count) : slides.Select(slide => slide.Number), findings);
            slides = kept;
        }

        slides = Skip(slides, slide => slide.Title, notes, findings);
        var chapters = Narration.DeckScript.Build(deck.Manifest, slides, Mode, TargetMinutes, language);
        return new NarrationScript(deck.Manifest.Deck.Title, notes.Author, language, chapters);
    }

    // A document's script: read, cleaned, cut into chapters, then said by the mode's rules or the assistant.
    private async Task<NarrationScript> DocumentScriptAsync(IWidgetContext context, IDocumentStores stores, string store, NarrationRange? range, string language, NarrationNotes notes, DeckFindings findings, Sensitivity? sensitivity, CancellationToken cancellationToken)
    {
        var path = StoreField.Normalize(Document);
        var parsed = await ReadDocumentAsync(context, stores, store, path, cancellationToken);
        var cleaned = DocumentCleaner.Clean(parsed.Content, path[(path.LastIndexOf('/') + 1)..]);
        if (cleaned.Counts.Describe() is { } dropped)
        {
            findings.Info(0, IssueCodes.NarrationCleanedUp, $"Left out for listening: {dropped}.", "Nothing to do.");
        }

        if (!cleaned.HeadingsFound && cleaned.Chapters.Count > 0)
        {
            findings.Info(0, IssueCodes.NarrationNoHeadings, $"\"{path}\" has no headings NeuRail recognizes, so the narration is one chapter.", "Use headings (Word heading styles, # in Markdown, numbered headings in a PDF) to get a chapter each.");
        }

        var chapters = cleaned.Chapters.ToList();
        if (range is not null)
        {
            chapters = InRange(chapters, cleaned, range, findings);
        }

        chapters = Skip(chapters, chapter => chapter.Title, notes, findings);
        var described = 0;
        var units = chapters.Select(chapter => (chapter.Title, Units: (IReadOnlyList<ScriptUnit>)Narration.DocumentScript.Units(chapter, ref described))).ToList();
        if (described > 0)
        {
            findings.Info(0, IssueCodes.NarrationDescribed, $"{described} {(described == 1 ? "table, figure or code block was" : "tables, figures and code blocks were")} described in a sentence or two instead of read.", "Nothing to do.");
        }

        var totalWords = units.Sum(chapter => chapter.Units.Sum(unit => unit.Sentences.Sum(NarrationSpeech.WordCount)));
        var budget = Narration.DocumentScript.Budget(TargetMinutes, totalWords);
        var summary = Mode == NarrationMode.Summary ? Narration.DocumentScript.Summarize(units, budget) : null;
        var rewriter = await RewriterAsync(context, findings, sensitivity, cancellationToken);
        var result = new List<ScriptChapter>(chapters.Count);
        for (var index = 0; index < chapters.Count; index++)
        {
            List<ScriptLine> lines = [];
            if (rewriter is not null)
            {
                var chapterWords = units[index].Units.Sum(unit => unit.Sentences.Sum(NarrationSpeech.WordCount));
                var share = Math.Max(25, (int)Math.Round((double)budget * chapterWords / Math.Max(1, totalWords)));
                if (await rewriter.RewriteAsync(chapters[index], index + 1, Mode, share, notes.Audience, cancellationToken) is { } paragraphs)
                {
                    foreach (var paragraph in paragraphs)
                    {
                        Narration.DocumentScript.AddLines(lines, NarrationSpeech.Sentences(paragraph), true, language);
                    }
                }
            }

            if (lines.Count == 0)
            {
                lines = summary is not null
                    ? Narration.DocumentScript.Lines(summary[index], NarrationMode.AsWritten, language)
                    : Narration.DocumentScript.Lines(units[index].Units, Mode, language);
            }

            result.Add(new ScriptChapter(index + 1, chapters[index].Title, chapters[index].Slide is null ? "chapter" : "slide", lines) { Slide = chapters[index].Slide });
        }

        if (rewriter is { Asked: > 0 } || rewriter is { Reused: > 0 })
        {
            context.RaiseTrace(TraceEntry.Create(TraceKind.Decision, $"Assistant: {rewriter.Asked} chapters written, {rewriter.Reused} reused from earlier runs."));
        }

        return new NarrationScript(cleaned.Title, notes.Author, language, result);
    }

    // The assistant's rewriter when one is set, the mode needs it and the words may leave this server.
    private async Task<ScriptRewriter?> RewriterAsync(IWidgetContext context, DeckFindings findings, Sensitivity? sensitivity, CancellationToken cancellationToken)
    {
        await Task.CompletedTask;
        if (Assistant.IsEmpty || Mode == NarrationMode.AsWritten)
        {
            return null;
        }

        if (sensitivity >= Core.Data.Sensitivity.Confidential)
        {
            context.RaiseTrace(TraceEntry.Create(TraceKind.Decision, "The document is Confidential, so its text doesn't go to the assistant: the narration uses the rules."));
            return null;
        }

        return new ScriptRewriter(context, Assistant, findings, sensitivity);
    }

    // The chapters inside Part to narrate: pages (blocks on those pages), slides, or chapters by number.
    private static List<DocChapter> InRange(List<DocChapter> chapters, CleanedDocument cleaned, NarrationRange range, DeckFindings findings)
    {
        switch (range.Unit)
        {
            case RangeUnit.Pages when cleaned.HasPages:
                var pages = chapters.SelectMany(chapter => chapter.Blocks).Select(block => block.Page).Distinct().ToList();
                Outside(range, pages, findings);
                return [.. chapters.Select(chapter => chapter with { Blocks = [.. chapter.Blocks.Where(block => range.Contains(block.Page))] }).Where(chapter => chapter.Blocks.Count > 0)];
            case RangeUnit.Slides when cleaned.HasSlides:
                Outside(range, chapters.Select(chapter => chapter.Slide ?? 0), findings);
                return [.. chapters.Where(chapter => chapter.Slide is { } slide && range.Contains(slide))];
            case RangeUnit.Chapters:
                Outside(range, Enumerable.Range(1, chapters.Count), findings);
                return [.. chapters.Where((_, index) => range.Contains(index + 1))];
            default:
                findings.Warning(0, IssueCodes.NarrationRangeOutside, $"This document has no {range.Unit.ToString().ToLowerInvariant()}, so Part to narrate is read as chapters.", "Write \"chapters\" and their numbers.");
                Outside(range with { Unit = RangeUnit.Chapters }, Enumerable.Range(1, chapters.Count), findings);
                return [.. chapters.Where((_, index) => range.Contains(index + 1))];
        }
    }

    // FCH8403 for numbers the range names that the input doesn't have.
    private static void Outside(NarrationRange range, IEnumerable<int> present, DeckFindings findings)
    {
        var have = present.ToHashSet();
        var missing = range.Spans.SelectMany(span => Enumerable.Range(span.From, Math.Min(span.To - span.From + 1, 1000))).Where(number => !have.Contains(number)).ToList();
        if (missing.Count > 0)
        {
            var unit = range.Unit.ToString().ToLowerInvariant();
            var level = missing.Count >= range.Spans.Sum(span => Math.Min(span.To - span.From + 1, 1000)) ? IssueSeverity.Error : IssueSeverity.Warning;
            var message = $"Part to narrate names {unit} {string.Join(", ", missing.Take(10))}{(missing.Count > 10 ? "…" : string.Empty)}, which the input doesn't have.";
            const string recommendation = "Check the numbers in Part to narrate.";
            findings.Add(0, level == IssueSeverity.Error ? ValidationIssue.Error(IssueCodes.NarrationRangeOutside, message, recommendation) : ValidationIssue.Warning(IssueCodes.NarrationRangeOutside, message, recommendation));
        }
    }

    // Narration notes' Skip: chapters whose titles contain a listed name are left out; a name that matches none is FCH8407.
    private static List<T> Skip<T>(List<T> items, Func<T, string> title, NarrationNotes notes, DeckFindings findings)
    {
        foreach (var name in notes.Skip.Where(name => !items.Any(item => title(item).Contains(name, StringComparison.OrdinalIgnoreCase))))
        {
            findings.Warning(0, IssueCodes.NarrationNoteUnmatched, $"Narration notes: no chapter is called \"{name}\", so nothing was skipped for it.", "Use a chapter's title as it appears in the document.");
        }

        return [.. items.Where(item => !notes.Skip.Any(name => title(item).Contains(name, StringComparison.OrdinalIgnoreCase)))];
    }

    // End with closes the last chapter; chapters with nothing to say are dropped and the rest numbered again.
    private static NarrationScript Finish(NarrationScript script, NarrationNotes notes, DeckFindings findings)
    {
        var chapters = script.Chapters.Where(chapter => chapter.Lines.Count > 0).ToList();
        if (notes.EndWith is { } end && chapters.Count > 0)
        {
            var last = chapters[^1];
            var line = NarrationSpeech.Sentence(end);
            chapters[^1] = last with { Lines = [.. last.Lines, new ScriptLine(line, NarrationSpeech.Spoken(line, script.Language), true)] };
        }

        if (chapters.Count == 0 && !findings.HasErrors)
        {
            findings.Error(0, IssueCodes.NarrationDocumentUnreadable, "There is nothing to narrate: no text is left after clean-up, Part to narrate and Skip.", "Check the input, Part to narrate and the notes' Skip.");
        }

        return script with { Chapters = [.. chapters.Select((chapter, index) => chapter with { Number = index + 1 })] };
    }

    // The chapters a draft narrates (DEC-089): the run's sample, flagged chapters first.
    private static List<ScriptChapter> Sample(IWidgetContext context, NarrationScript script, DeckFindings findings)
    {
        var flagged = findings.Issues.Where(found => found.Issue.Severity >= IssueSeverity.Warning).Select(found => found.Slide).ToHashSet();
        var candidates = script.Chapters.Select(chapter => new SampleCandidate(chapter.Number, chapter.Kind) { Flagged = flagged.Contains(chapter.Number) && chapter.Number > 0 }).ToList();
        var picked = Sampling.Pick(candidates, context.Run.Sample).ToHashSet();
        return [.. script.Chapters.Where(chapter => picked.Contains(chapter.Number))];
    }

    // The joined voice with the music under it, or null with FCH8309 when FFmpeg refuses the music.
    private async Task<ReadOnlyMemory<byte>?> MixAsync(IWidgetContext context, IAudioEncoder encoder, Mp3Audio joined, MusicFile music, Mp3Format format, CancellationToken cancellationToken)
    {
        try
        {
            using var output = new MemoryStream();
            var request = new Mp3EncodeRequest(joined.Frames, format) { Music = new VideoMusic(music.Content, music.Extension, MediaFiles.MusicDuckDb, []), Duration = joined.Duration };
            await encoder.EncodeMp3Async(request, output, cancellationToken);
            return Mp3File.Read(output.ToArray()).Frames;
        }
        catch (WidgetException)
        {
            context.ReportIssue(ValidationIssue.Warning(IssueCodes.MusicUnreadable, $"FFmpeg couldn't read the music \"{Music}\", so the narration has no music.", "Use an MP3, WAV or M4A under 50 MB and 30 minutes."));
            return null;
        }
    }

    // Narration notes from the store, or none.
    private async Task<NarrationNotes> ReadNotesAsync(IWidgetContext context, IDocumentStores stores, string store, DeckFindings findings, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(NarrationNotes))
        {
            return Narration.NarrationNotes.None;
        }

        var text = await MediaFiles.ReadStoryboardTextAsync(context, stores, store, StoreField.Normalize(NarrationNotes), "narration notes", cancellationToken);
        var read = StoryboardParser.Parse(text);
        foreach (var issue in read.Issues)
        {
            findings.Add(0, issue);
        }

        if (read.Document.Kind != StoryboardKind.Narration)
        {
            findings.Error(0, IssueCodes.StoryboardSyntax, $"This is a {read.Document.Kind.ToString().ToUpperInvariant()} storyboard; Audio Narration reads NARRATION notes.", "Start the notes with the line NARRATION.");
        }

        return Narration.NarrationNotes.Read(read.Document, findings);
    }

    // Reads and parses the document with the parser for its type, within the size limit (FCH8402).
    private static async Task<Core.Data.Document> ReadDocumentAsync(IWidgetContext context, IDocumentStores stores, string store, string path, CancellationToken cancellationToken)
    {
        var name = path[(path.LastIndexOf('/') + 1)..];
        var parser = context.Services.GetRequiredService<DocumentParserRegistry>().Find(name);
        if (parser is null)
        {
            Fail(context, $"NeuRail has no reader for \"{name}\".", "Use a PDF, Word, PowerPoint, text, Markdown or web page file.");
        }

        byte[]? bytes;
        try
        {
            bytes = await MediaFiles.ReadCappedAsync(stores, store, path, MaxDocumentBytes, cancellationToken);
        }
        catch (FileNotFoundException)
        {
            throw new WidgetException($"The store has no document \"{path}\".", "Fix the Document path, or copy the file into the store.");
        }

        if (bytes is null)
        {
            Fail(context, $"\"{path}\" is larger than {MaxDocumentBytes / (1024 * 1024)} MB.", "Narrate a smaller file, or split it.");
        }

        using var content = new MemoryStream(bytes!, writable: false);
        return await parser!.ParseAsync(content, name, cancellationToken);
    }

    private static void Fail(IWidgetContext context, string message, string recommendation)
    {
        context.ReportIssue(ValidationIssue.Error(IssueCodes.NarrationDocumentUnreadable, message, recommendation));
        throw new WidgetException(message, recommendation);
    }

    private static Task StopOnErrorsAsync(DeckFindings findings, IWidgetContext context)
    {
        if (findings.HasErrors)
        {
            findings.Report(context);
        }

        return Task.CompletedTask;
    }
}
