using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using NeuRail.Core.Validation;

namespace NeuRail.Core.Storyboards;

/// <summary>A storyboard and what the parser found wrong with it, each issue with its line.</summary>
/// <param name="Document">The storyboard as far as it reads.</param>
/// <param name="Issues">Errors stop a run; warnings let it finish.</param>
public sealed record StoryboardReadResult(StoryboardDocument Document, IReadOnlyList<ValidationIssue> Issues)
{
    /// <summary>Whether any issue is an error.</summary>
    public bool HasErrors => Issues.Any(issue => issue.Severity == IssueSeverity.Error);
}

/// <summary>
/// Reads the line-based storyboard grammar shared by Presentation, Doodle Video and Audio Narration (DEC-085, spec
/// "Storyboard grammar", plan §5). It is forgiving: labels match in any case, <c>&gt;</c> stands for <c>›</c> and
/// <c>-&gt;</c> for <c>→</c>, a field's text runs on until the next label, and only known labels or ALL-CAPS words start a
/// field, so "Here's the thing: …" stays text (G1). WASM-safe and without I/O, so the editor can check a storyboard.
/// </summary>
public static partial class StoryboardParser
{
    /// <summary>Reads a storyboard.</summary>
    /// <param name="text">The storyboard's text; null reads as empty.</param>
    /// <returns>The storyboard and its issues.</returns>
    public static StoryboardReadResult Parse(string? text)
    {
        text ??= string.Empty;
        if (text.Length > StoryboardLimits.MaxCharacters)
        {
            return new StoryboardReadResult(StoryboardDocument.Empty, [Error(1, $"The storyboard has {text.Length:N0} characters; NeuRail reads at most {StoryboardLimits.MaxCharacters:N0}.", "Split it into two decks.")]);
        }

        var reader = new Reader();
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        for (var i = 0; i < lines.Length && !reader.Stopped; i++)
        {
            reader.Read(lines[i], i + 1);
        }

        return reader.Finish();
    }

    // The longest storyboard line read.
    private const int MaxLineCharacters = 10_000;

    // A line quoted in a message, cut to 80 characters.
    private static string Short(string text) => text.Length > 80 ? text[..80] + "…" : text;

    private static ValidationIssue Error(int line, string message, string recommendation) =>
        ValidationIssue.Error(IssueCodes.StoryboardSyntax, $"Line {line}: {message}", recommendation) with { Line = line };

    [GeneratedRegex(@"^(?<word>slide)\s+(?<number>\d{1,4})(?<rest>.*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SlidePattern();

    [GeneratedRegex(@"^(?<word>scene)\b(?<rest>.*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SceneWordPattern();

    [GeneratedRegex(@"^scene\s+(?<place>after|before)\s+slide\s+(?<number>\d{1,4})\s*(?:[-–—:]\s*(?<title>.*))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ScenePattern();

    [GeneratedRegex(@"^(?<word>beat)\s+(?<number>\d{1,4})\s*(?<rest>.*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BeatPattern();

    [GeneratedRegex(@"^(?<label>[A-Za-z][A-Za-z ]{0,30}?)\s*:(?<text>.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex LabelPattern();

    [GeneratedRegex(@"^open\s+items\s*:?\s*(?<text>.*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OpenItemsPattern();

    [GeneratedRegex(@"^[\p{L}\p{N}][\p{L}\p{N} _-]{0,39}$", RegexOptions.CultureInvariant)]
    private static partial Regex AliasNamePattern();

    [GeneratedRegex(@"\{#(?<anchor>[a-z0-9-]{1,40})\}\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex AnchorPattern();

    private enum Section
    {
        Preamble,
        Header,
        Sources,
        Images,
        OpenItems,
        Slide,
        Scene,
    }

    private enum Part
    {
        Slide,
        Notes,
        Beat,
        Video,
    }

    private sealed class FieldBuilder(string label, int line, string first)
    {
        public string Label { get; } = label;

        public int Line { get; } = line;

        public List<(string Raw, int Line)> Lines { get; } = first.Length > 0 ? [(first, line)] : [];

        public string Text()
        {
            var text = string.Join(' ', Lines.Select(entry => entry.Raw.Trim()).Where(entry => entry.Length > 0));
            return text.Length > StoryboardLimits.MaxFieldCharacters ? text[..StoryboardLimits.MaxFieldCharacters] : text;
        }
    }

    private sealed class BeatBuilder(int number, int line)
    {
        public int Number { get; } = number;

        public int Line { get; } = line;

        public List<StoryboardField> Fields { get; } = [];

        public ElementRef? On { get; set; }
    }

    private sealed class SlideBuilder(int number, string title, int line, string? anchor)
    {
        public int Number { get; } = number;

        public string Title { get; } = title;

        public int Line { get; } = line;

        public string? Anchor { get; } = anchor;

        public List<StoryboardField> Fields { get; } = [];

        public List<ContentLine> Content { get; } = [];

        public List<DataRef> Data { get; } = [];

        public List<StoryboardImage> Images { get; } = [];

        public int? NotesLine { get; set; }

        public string? Say { get; set; }

        public List<StoryboardBeat> Beats { get; } = [];

        public List<StoryboardField> Video { get; } = [];

        public StoryboardSlide Build() => new(Number, Title, Line)
        {
            Anchor = Anchor,
            Fields = Fields,
            Content = Content,
            Data = Data,
            Images = Images,
            Notes = NotesLine is { } notes && (Say is not null || Beats.Count > 0) ? new StoryboardNotes(Say, Beats, notes) : null,
            Video = Video.Count > 0 ? new StoryboardVideoHints(Video) : null,
        };
    }

    private sealed class Reader
    {
        private readonly List<ValidationIssue> _issues = [];
        private readonly List<StoryboardField> _header = [];
        private readonly List<StoryboardAlias> _sources = [];
        private readonly List<StoryboardAlias> _images = [];
        private readonly List<StoryboardSlide> _slides = [];
        private readonly List<StoryboardScene> _scenes = [];
        private readonly List<string> _openItems = [];
        private StoryboardKind? _kind;
        private Section _section = Section.Preamble;
        private Part _part = Part.Slide;
        private SlideBuilder? _slide;
        private BeatBuilder? _beat;
        private (ScenePlacement Placement, int Slide, string Title, int Line, List<StoryboardField> Fields)? _scene;
        private FieldBuilder? _field;
        private int _blocks;

        public bool Stopped { get; private set; }

        private StoryboardKind Kind => _kind ?? StoryboardKind.Presentation;

        public void Read(string raw, int line)
        {
            var trimmed = raw.Trim();
            if (trimmed.Length == 0)
            {
                return;
            }

            // No storyboard line is this long; refusing it keeps every pattern below cheap and every message short.
            if (trimmed.Length > MaxLineCharacters)
            {
                Add(Error(line, $"Line {line} has {trimmed.Length:N0} characters; a storyboard line has at most {MaxLineCharacters:N0}.", "Break the paragraph into shorter lines."));
                return;
            }

            if (StructuralLine(trimmed, line))
            {
                return;
            }

            switch (_section)
            {
                case Section.Sources:
                case Section.Images:
                    AliasEntry(trimmed, line);
                    break;
                case Section.OpenItems:
                    _openItems.Add(trimmed);
                    break;
                case Section.Preamble:
                case Section.Header:
                    HeaderLine(raw, trimmed, line);
                    break;
                case Section.Slide:
                    SlideLine(raw, trimmed, line);
                    break;
                default:
                    SceneLine(raw, trimmed, line);
                    break;
            }
        }

        public StoryboardReadResult Finish()
        {
            CloseBlock();
            if (Kind == StoryboardKind.Presentation && _slides.Count == 0 && !Stopped)
            {
                Add(ValidationIssue.Error(IssueCodes.StoryboardSyntax, "The storyboard has no SLIDE blocks.", "Write one block per slide, starting with a line such as SLIDE 1 – Title.") with { Line = 1 });
            }

            if (Kind == StoryboardKind.Presentation)
            {
                CheckNumbering();
            }

            var document = new StoryboardDocument(Kind, _header, _sources, _images, _slides, _scenes, _openItems);
            if (Kind == StoryboardKind.Presentation && document.SlideCount is { } count && count != _slides.Count && _slides.Count > 0)
            {
                Add(ValidationIssue.Warning(
                    IssueCodes.StoryboardSlideCount,
                    $"The header says Slides: {count}, but the storyboard has {_slides.Count} slide blocks.",
                    "Change the header's Slides, or add or remove slide blocks."));
            }

            return new StoryboardReadResult(document, _issues);
        }

        // Kind, SOURCES, IMAGES, OPEN ITEMS, SLIDE, SCENE and BEAT lines; true when the line was one.
        private bool StructuralLine(string trimmed, int line)
        {
            var upper = trimmed.TrimEnd(':').Trim().ToUpperInvariant();
            if (_kind is null && _slides.Count == 0 && _slide is null && _section is Section.Preamble && upper is "PRESENTATION" or "VIDEO" or "NARRATION" && !trimmed.EndsWith(':'))
            {
                _kind = upper switch { "VIDEO" => StoryboardKind.Video, "NARRATION" => StoryboardKind.Narration, _ => StoryboardKind.Presentation };
                _section = Section.Header;
                return true;
            }

            if (upper is "SOURCES" or "IMAGES" && _slide is null && _scene is null)
            {
                CloseField();
                _section = upper == "SOURCES" ? Section.Sources : Section.Images;
                return true;
            }

            if (OpenItemsPattern().Match(trimmed) is { Success: true } open)
            {
                CloseBlock();
                _section = Section.OpenItems;
                Add(ValidationIssue.Error(
                    IssueCodes.StoryboardOpenItems,
                    $"Line {line}: the storyboard still has an OPEN ITEMS list from your AI assistant's draft.",
                    "Resolve the open items with your AI assistant, remove the list, and run again.") with
                { Line = line });
                if (open.Groups["text"].Value.Trim() is { Length: > 0 } first)
                {
                    _openItems.Add(first);
                }

                return true;
            }

            if (SlidePattern().Match(trimmed) is { Success: true } slide)
            {
                var rest = slide.Groups["rest"].Value.Trim();
                if (rest.Length == 0 || rest[0] is '-' or '–' or '—' or ':' || AnchorPattern().IsMatch(rest))
                {
                    StartSlide(int.Parse(slide.Groups["number"].Value, CultureInfo.InvariantCulture), rest, line);
                    return true;
                }

                if (slide.Groups["word"].Value == "SLIDE")
                {
                    Add(Error(line, $"\"{Short(trimmed)}\" isn't a slide line.", "Write SLIDE, its number, a dash and a short name, such as SLIDE 3 – Revenue vs target."));
                    return true;
                }

                return false;
            }

            if (SceneWordPattern().Match(trimmed) is { Success: true } word && (word.Groups["word"].Value == "SCENE" || ScenePattern().IsMatch(trimmed)))
            {
                if (ScenePattern().Match(trimmed) is { Success: true } scene)
                {
                    StartScene(scene, line);
                }
                else
                {
                    Add(Error(line, $"\"{Short(trimmed)}\" isn't a scene line.", "Write SCENE after SLIDE 8 – Title, or SCENE before SLIDE 1 – Title."));
                }

                return true;
            }

            if (_section != Section.Slide)
            {
                return false;
            }

            if (BeatPattern().Match(trimmed) is { Success: true } beat)
            {
                var rest = beat.Groups["rest"].Value.Trim();
                if (rest.Length == 0 || rest[0] is '-' or '–' or '—' or ':')
                {
                    StartBeat(int.Parse(beat.Groups["number"].Value, CultureInfo.InvariantCulture), line);
                    return true;
                }
            }

            // An all-caps BEAT that isn't "BEAT n" is a mistyped beat line, not text.
            if (trimmed.StartsWith("BEAT ", StringComparison.Ordinal) && !trimmed.Contains(':', StringComparison.Ordinal))
            {
                Add(Error(line, $"\"{Short(trimmed)}\" isn't a beat line.", "Write BEAT and its number alone on a line, such as BEAT 2."));
                return true;
            }

            return false;
        }

        private void AliasEntry(string trimmed, int line)
        {
            var list = _section == Section.Sources ? _sources : _images;
            var name = _section == Section.Sources ? "SOURCES" : "IMAGES";
            var equals = trimmed.IndexOf('=', StringComparison.Ordinal);
            var alias = equals > 0 ? trimmed[..equals].Trim() : string.Empty;
            var file = equals > 0 ? trimmed[(equals + 1)..].Trim() : string.Empty;
            if (alias.Length == 0 || file.Length == 0)
            {
                Add(Error(line, $"\"{Short(trimmed)}\" isn't a {name} line.", $"Write one short name and file per line under {name}, such as Sales = Sales_Ops_2026.xlsx."));
                return;
            }

            if (!AliasNamePattern().IsMatch(alias) || file.Length > 255 || file.Contains('[', StringComparison.Ordinal))
            {
                Add(Error(line, $"\"{Short(trimmed)}\" isn't a short name and a file name.", "Short names are letters, digits, spaces, dashes or underscores (at most 40); replace any [placeholder] from the template."));
                return;
            }

            if (_sources.Concat(_images).Any(known => string.Equals(known.Alias, alias, StringComparison.OrdinalIgnoreCase)))
            {
                Add(Error(line, $"the short name \"{alias}\" is used twice.", "Give each source and image its own short name."));
                return;
            }

            list.Add(new StoryboardAlias(alias, file, line));
        }

        private void HeaderLine(string raw, string trimmed, int line)
        {
            if (LabelPattern().Match(trimmed) is { Success: true } label)
            {
                CloseField();
                var name = Collapse(label.Groups["label"].Value);
                var known = StoryboardLabels.Header.FirstOrDefault(header => string.Equals(header, name, StringComparison.OrdinalIgnoreCase));
                if (known is null && Kind == StoryboardKind.Presentation)
                {
                    Add(ValidationIssue.Warning(IssueCodes.StoryboardUnknownLabel, $"Line {line}: the header label \"{name}\" isn't one NeuRail uses; it is kept as context.", "Use Title, Audience, Tone, Slides, Key message or Language.") with { Line = line });
                }

                _field = new FieldBuilder(known ?? name, line, label.Groups["text"].Value);
                _section = Section.Header;
                return;
            }

            if (_field is not null)
            {
                _field.Lines.Add((raw, line));
            }
        }

        private void SlideLine(string raw, string trimmed, int line)
        {
            var slide = _slide!;
            if (Label(trimmed, StoryboardLabels.Slide, line) is not { } label)
            {
                if (_field is not null)
                {
                    _field.Lines.Add((raw, line));
                }
                else
                {
                    Add(ValidationIssue.Warning(IssueCodes.StoryboardUnknownLabel, $"Line {line}: text outside any label in slide {slide.Number}; it is kept as context.", "Start the line with a label such as CONTENT: or SAY:.") with { Line = line });
                    slide.Fields.Add(new StoryboardField(string.Empty, trimmed, line));
                }

                return;
            }

            CloseField();
            var (name, text) = label;
            switch (name)
            {
                case StoryboardLabels.Notes:
                    slide.NotesLine ??= line;
                    _part = Part.Notes;
                    CloseBeat();
                    if (text.Trim().Length > 0)
                    {
                        _field = new FieldBuilder(StoryboardLabels.Say, line, text);
                    }

                    return;
                case StoryboardLabels.Video:
                    _part = Part.Video;
                    CloseBeat();
                    if (text.Trim().Length > 0)
                    {
                        _field = new FieldBuilder(StoryboardLabels.Show, line, text);
                    }

                    return;
                case StoryboardLabels.On or StoryboardLabels.Say or StoryboardLabels.Highlight or StoryboardLabels.Show or StoryboardLabels.Special when _part == Part.Beat:
                    break;
                case StoryboardLabels.Say:
                    slide.NotesLine ??= line;
                    _part = _beat is null ? Part.Notes : _part;
                    break;
                case StoryboardLabels.Show or StoryboardLabels.Highlight or StoryboardLabels.Special:
                    _part = Part.Video;
                    break;
                default:
                    _part = Part.Slide;
                    CloseBeat();
                    break;
            }

            _field = new FieldBuilder(name, line, text);
        }

        private void SceneLine(string raw, string trimmed, int line)
        {
            if (Label(trimmed, StoryboardLabels.Scene, line) is { } label)
            {
                CloseField();
                _field = new FieldBuilder(label.Name, line, label.Text);
            }
            else if (_field is not null)
            {
                _field.Lines.Add((raw, line));
            }
            else
            {
                Add(ValidationIssue.Warning(IssueCodes.StoryboardUnknownLabel, $"Line {line}: text outside any label in a scene; it is kept as context.", "Start the line with a label such as SHOW: or SAY:.") with { Line = line });
                _scene!.Value.Fields.Add(new StoryboardField(string.Empty, trimmed, line));
            }
        }

        // A known label for the block, or an ALL-CAPS word run (kept with FCH8004); null when the line is text (G1).
        private (string Name, string Text)? Label(string trimmed, IReadOnlySet<string> known, int line)
        {
            if (LabelPattern().Match(trimmed) is not { Success: true } match)
            {
                return null;
            }

            var name = Collapse(match.Groups["label"].Value);
            if (known.Contains(name) || (_part == Part.Beat && StoryboardLabels.Beat.Contains(name)))
            {
                return (name.ToUpperInvariant(), match.Groups["text"].Value);
            }

            if (name.Count(char.IsLetter) >= 2 && name == name.ToUpperInvariant())
            {
                Add(ValidationIssue.Warning(IssueCodes.StoryboardUnknownLabel, $"Line {line}: the label \"{name}\" isn't one NeuRail knows; it is kept as context.", "Check the spelling against the template's labels.") with { Line = line });
                return (name, match.Groups["text"].Value);
            }

            return null;
        }

        private void StartSlide(int number, string rest, int line)
        {
            CloseBlock();
            if (!Count(line))
            {
                return;
            }

            string? anchor = null;
            if (AnchorPattern().Match(rest) is { Success: true } found)
            {
                anchor = found.Groups["anchor"].Value;
                rest = rest[..found.Index];
            }

            _slide = new SlideBuilder(number, rest.TrimStart('-', '–', '—', ':').Trim(), line, anchor);
            _section = Section.Slide;
            _part = Part.Slide;
        }

        private void StartScene(Match scene, int line)
        {
            CloseBlock();
            if (!Count(line))
            {
                return;
            }

            var placement = string.Equals(scene.Groups["place"].Value, "before", StringComparison.OrdinalIgnoreCase) ? ScenePlacement.Before : ScenePlacement.After;
            _scene = (placement, int.Parse(scene.Groups["number"].Value, CultureInfo.InvariantCulture), scene.Groups["title"].Value.Trim(), line, []);
            _section = Section.Scene;
        }

        private void StartBeat(int number, int line)
        {
            CloseField();
            CloseBeat();
            var slide = _slide!;
            if (slide.Beats.Count >= StoryboardLimits.MaxBeats)
            {
                Add(Error(line, $"slide {slide.Number} has more than {StoryboardLimits.MaxBeats} beats.", "Split the slide into two."));
                _part = Part.Notes;
                return;
            }

            slide.NotesLine ??= line;
            _beat = new BeatBuilder(number, line);
            _part = Part.Beat;
        }

        private bool Count(int line)
        {
            if (++_blocks <= StoryboardLimits.MaxBlocks)
            {
                return true;
            }

            Add(Error(line, $"the storyboard has more than {StoryboardLimits.MaxBlocks} slide and scene blocks.", "Split it into two decks."));
            Stopped = true;
            return false;
        }

        private void CloseBlock()
        {
            CloseField();
            CloseBeat();
            if (_slide is not null)
            {
                _slides.Add(_slide.Build());
                _slide = null;
            }

            if (_scene is { } scene)
            {
                _scenes.Add(new StoryboardScene(scene.Placement, scene.Slide, scene.Title, scene.Fields, scene.Line));
                _scene = null;
            }
        }

        private void CloseBeat()
        {
            if (_beat is not null && _slide is not null)
            {
                var say = StoryboardFields.Find(_beat.Fields, StoryboardLabels.Say) ?? string.Empty;
                _slide.Beats.Add(new StoryboardBeat(_beat.Number, _beat.On, say, [.. _beat.Fields.Where(field => field.Label is not StoryboardLabels.Say and not StoryboardLabels.On)], _beat.Line));
            }

            _beat = null;
        }

        private void CloseField()
        {
            if (_field is not { } field)
            {
                return;
            }

            _field = null;
            if (_section is Section.Header or Section.Preamble)
            {
                _header.Add(new StoryboardField(field.Label, field.Text(), field.Line));
                return;
            }

            if (_section == Section.Scene)
            {
                _scene!.Value.Fields.Add(new StoryboardField(field.Label, field.Text(), field.Line));
                return;
            }

            var slide = _slide!;
            switch (field.Label)
            {
                case StoryboardLabels.On when _beat is not null:
                    if (ElementRef.TryParse(field.Text(), out var on, out var error))
                    {
                        _beat.On = on;
                    }
                    else
                    {
                        Add(Error(field.Line, error!, "Point ON at title, chart, chart › Q3, point 2, an image's short name, box › label or arrow › from → to."));
                    }

                    break;
                case var _ when _beat is not null && StoryboardLabels.Beat.Contains(field.Label):
                    _beat.Fields.Add(new StoryboardField(field.Label, field.Text(), field.Line));
                    break;
                case StoryboardLabels.Say:
                    slide.Say = slide.Say is null ? field.Text() : slide.Say + " " + field.Text();
                    break;
                case StoryboardLabels.Show or StoryboardLabels.Highlight or StoryboardLabels.Special:
                    slide.Video.Add(new StoryboardField(field.Label, field.Text(), field.Line));
                    break;
                case StoryboardLabels.Content:
                    Content(slide, field);
                    break;
                case StoryboardLabels.Data:
                    foreach (var (raw, line) in field.Lines.Where(entry => entry.Raw.Trim().Length > 0))
                    {
                        if (DataRef.TryParse(raw.Trim(), line, out var data, out var problem))
                        {
                            slide.Data.Add(data!);
                        }
                        else
                        {
                            Add(Error(line, problem!, "Write DATA: Source › Sheet: column, column; a sub-column is Revenue › Actual, and a name with a comma goes in double quotes."));
                        }
                    }

                    break;
                case StoryboardLabels.Image:
                    foreach (var (raw, line) in field.Lines.Where(entry => entry.Raw.Trim().Length > 0))
                    {
                        Image(slide, raw.Trim(), line);
                    }

                    break;
                default:
                    slide.Fields.Add(new StoryboardField(field.Label, field.Text(), field.Line));
                    break;
            }
        }

        private static void Content(SlideBuilder slide, FieldBuilder field)
        {
            foreach (var (raw, line) in field.Lines)
            {
                var trimmed = raw.Trim();
                if (trimmed.Length == 0)
                {
                    continue;
                }

                var bullet = trimmed.Length > 1 && trimmed[0] is '-' or '•' or '*' or '–' && char.IsWhiteSpace(trimmed[1]);
                if (bullet)
                {
                    var indent = raw.Length - raw.TrimStart().Length;
                    var level = line != field.Line && (raw.StartsWith('\t') || indent >= 2) ? 2 : 1;
                    slide.Content.Add(new ContentLine(trimmed[1..].Trim(), level, line));
                }
                else if (slide.Content.Count > 0 && slide.Content[^1].Level > 0 && line != field.Line)
                {
                    var last = slide.Content[^1];
                    slide.Content[^1] = last with { Text = last.Text + " " + trimmed };
                }
                else
                {
                    slide.Content.Add(new ContentLine(trimmed, 0, line));
                }
            }
        }

        private void Image(SlideBuilder slide, string text, int line)
        {
            var parts = text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0 || parts.Length > 3 || !AliasNamePattern().IsMatch(parts[0]))
            {
                Add(Error(line, $"\"{Short(text)}\" isn't an IMAGE line.", "Write IMAGE: short name, position (left, right, full, background), Keep or Redraw."));
                return;
            }

            var position = ImagePosition.Auto;
            var treatment = ImageTreatment.Keep;
            foreach (var part in parts.Skip(1))
            {
                switch (part.ToLowerInvariant())
                {
                    case "keep": treatment = ImageTreatment.Keep; break;
                    case "redraw": treatment = ImageTreatment.Redraw; break;
                    case "left": position = ImagePosition.Left; break;
                    case "right": position = ImagePosition.Right; break;
                    case "full": position = ImagePosition.Full; break;
                    case "background": position = ImagePosition.Background; break;
                    case "centre" or "center": position = ImagePosition.Centre; break;
                    default:
                        Add(Error(line, $"\"{part}\" isn't a position or Keep/Redraw.", "Use left, right, full, background or centre, and Keep or Redraw."));
                        return;
                }
            }

            slide.Images.Add(new StoryboardImage(parts[0], position, treatment, line));
        }

        private void CheckNumbering()
        {
            var numbers = _slides.Select(slide => slide.Number).ToList();
            var duplicates = numbers.GroupBy(number => number).Where(group => group.Count() > 1).Select(group => group.Key).Order().ToList();
            var sorted = numbers.Distinct().Order().ToList();
            var gaps = sorted.Count == 0 ? [] : Enumerable.Range(1, sorted[^1]).Except(sorted).ToList();
            if (duplicates.Count > 0 || gaps.Count > 0)
            {
                var what = new StringBuilder();
                if (duplicates.Count > 0)
                {
                    what.Append("used twice: ").Append(string.Join(", ", duplicates.Take(10)));
                }

                if (gaps.Count > 0)
                {
                    what.Append(what.Length > 0 ? "; " : string.Empty).Append("missing: ").Append(string.Join(", ", gaps.Take(10)));
                }

                Add(ValidationIssue.Warning(IssueCodes.StoryboardNumbering, $"Slide numbers {what}. The slides keep the storyboard's order.", "Number the slides 1, 2, 3, … in order."));
            }
        }

        private void Add(ValidationIssue issue)
        {
            if (_issues.Count < StoryboardLimits.MaxIssues)
            {
                _issues.Add(issue);
            }
        }

        private static string Collapse(string label) => string.Join(' ', label.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}
