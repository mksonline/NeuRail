namespace NeuRail.Widgets.Media.Narration;

/// <summary>One voice clip's worth of the script: what the transcript shows and what the voice says.</summary>
/// <param name="Display">The text as written, for the transcript.</param>
/// <param name="Spoken">The text the voice says (numbers spoken, initialisms spelled).</param>
/// <param name="StartsParagraph">Whether it starts a paragraph (a longer pause before it, a new paragraph in the transcript).</param>
internal sealed record ScriptLine(string Display, string Spoken, bool StartsParagraph);

/// <summary>One chapter of the narration.</summary>
/// <param name="Number">Its position, from 1.</param>
/// <param name="Title">Its title, the chapter marker's name.</param>
/// <param name="Kind">Its kind for sampling: <c>slide</c>, <c>section</c>, <c>intro</c> or <c>chapter</c>.</param>
/// <param name="Lines">What is said, in order.</param>
internal sealed record ScriptChapter(int Number, string Title, string Kind, IReadOnlyList<ScriptLine> Lines)
{
    /// <summary>The slide it narrates, for a deck or a PowerPoint document.</summary>
    public int? Slide { get; init; }

    /// <summary>The artifact subject of its pieces: <c>chapter-03</c>.</summary>
    public string Subject => $"chapter-{Number:00}";
}

/// <summary>The narration's script: what each chapter says.</summary>
/// <param name="Title">The narration's title (ID3 TIT2).</param>
/// <param name="Author">Its author (ID3 TPE1), or null.</param>
/// <param name="Language">The language the voice speaks, such as <c>en-CA</c>.</param>
/// <param name="Chapters">The chapters, in order.</param>
internal sealed record NarrationScript(string Title, string? Author, string Language, IReadOnlyList<ScriptChapter> Chapters)
{
    /// <summary>Every word the voice says.</summary>
    public int Words => Chapters.Sum(chapter => chapter.Lines.Sum(line => Core.Services.WordTimings.Words(line.Spoken).Count));
}
