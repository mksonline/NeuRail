using NeuRail.Core.Services;
using NeuRail.Core.Storyboards;
using NeuRail.Core.Validation;
using NeuRail.Widgets.Media.Shared;

namespace NeuRail.Widgets.Media.Narration;

/// <summary>
/// Narration notes (user guide "Narration notes"): a <c>NARRATION</c> storyboard whose header steers the narration.
/// Audience goes to the assistant; Skip leaves out chapters by name; Say it like this respells words for the voice;
/// End with closes the last chapter; Author and Language fill the ID3 author and the voice's language. Any other label is
/// FCH8407.
/// </summary>
/// <param name="Audience">Who listens, or null.</param>
/// <param name="Skip">Chapter names to leave out.</param>
/// <param name="Pronunciations">Respellings for the voice.</param>
/// <param name="EndWith">A closing sentence, or null.</param>
/// <param name="Author">The author for the ID3 tag, or null.</param>
/// <param name="Language">The language, or null.</param>
internal sealed record NarrationNotes(string? Audience, IReadOnlyList<string> Skip, IReadOnlyList<Pronunciation> Pronunciations, string? EndWith, string? Author, string? Language)
{
    /// <summary>No notes.</summary>
    public static NarrationNotes None { get; } = new(null, [], [], null, null, null);

    private static readonly string[] Known = ["Audience", "Skip", "Say it like this", "End with", "Author", "Language", "Title"];

    /// <summary>Reads the notes' header.</summary>
    /// <param name="notes">The parsed notes.</param>
    /// <param name="findings">Receives FCH8407 for unknown labels and FCH8314 for unreadable respellings.</param>
    /// <returns>The notes.</returns>
    public static NarrationNotes Read(StoryboardDocument notes, DeckFindings findings)
    {
        ArgumentNullException.ThrowIfNull(notes);
        ArgumentNullException.ThrowIfNull(findings);
        foreach (var field in notes.Header.Where(field => !Known.Contains(field.Label, StringComparer.OrdinalIgnoreCase)))
        {
            findings.Warning(0, IssueCodes.NarrationNoteUnmatched, $"Narration notes, line {field.Line}: Audio Narration doesn't use \"{Cut(field.Label)}\", so it is ignored.", $"Use {string.Join(", ", Known)}.");
        }

        var say = notes.Header.Where(field => string.Equals(field.Label, "Say it like this", StringComparison.OrdinalIgnoreCase)).Select(field => ("Say it like this: " + field.Text, field.Line)).ToList();
        var specials = VideoInstructions.Specials(say);
        foreach (var unknown in specials.Unknown)
        {
            findings.Warning(0, IssueCodes.UnknownSpecial, $"Narration notes: \"{Cut(unknown)}\" isn't a respelling, so it is ignored.", "Write it as \"Say it like this: Deloitte = deh-LOY-t\".");
        }

        var skip = (notes.Field("Skip") ?? string.Empty).Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(name => name.Length > 0).Take(100).ToList();
        return new NarrationNotes(Text(notes.Audience), skip, specials.Pronunciations, Text(notes.Field("End with")), Text(notes.Field("Author")), Text(notes.Language));
    }

    private static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string Cut(string text) => text.Length > 80 ? text[..80] + "…" : text;
}
