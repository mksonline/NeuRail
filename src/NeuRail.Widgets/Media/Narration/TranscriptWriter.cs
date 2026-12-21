using System.Globalization;
using System.Text;

namespace NeuRail.Widgets.Media.Narration;

/// <summary>
/// The narration's transcript (spec "transcriptFile", M13.3 plan §4): Markdown with the title, then each chapter as
/// <c>## mm:ss · title</c> and its written text paragraph by paragraph. Times are estimated (marked with ~) in a script
/// preview; chapters a draft leaves out are listed at the end.
/// </summary>
internal static class TranscriptWriter
{
    /// <summary>Writes the transcript.</summary>
    /// <param name="script">The script.</param>
    /// <param name="chapters">The chapters heard, in order.</param>
    /// <param name="starts">Each heard chapter's start in seconds.</param>
    /// <param name="estimated">Whether the times are estimates.</param>
    /// <param name="leftOut">Chapters a draft leaves out.</param>
    /// <returns>The Markdown.</returns>
    public static string Write(NarrationScript script, IReadOnlyList<ScriptChapter> chapters, IReadOnlyList<double> starts, bool estimated, IReadOnlyList<ScriptChapter> leftOut)
    {
        ArgumentNullException.ThrowIfNull(script);
        var text = new StringBuilder();
        text.Append("# ").Append(OneLine(script.Title)).Append("\n\n");
        if (script.Author is { Length: > 0 } author)
        {
            text.Append("By ").Append(OneLine(author)).Append("\n\n");
        }

        for (var index = 0; index < chapters.Count; index++)
        {
            var chapter = chapters[index];
            text.Append("## ").Append(estimated ? "~" : string.Empty).Append(Clock(index < starts.Count ? starts[index] : 0)).Append(" · ").Append(OneLine(chapter.Title)).Append("\n\n");
            var paragraph = new StringBuilder();
            foreach (var line in chapter.Lines)
            {
                if (line.StartsParagraph && paragraph.Length > 0)
                {
                    text.Append(paragraph).Append("\n\n");
                    paragraph.Clear();
                }

                if (paragraph.Length > 0)
                {
                    paragraph.Append(' ');
                }

                paragraph.Append(line.Display);
            }

            if (paragraph.Length > 0)
            {
                text.Append(paragraph).Append("\n\n");
            }
        }

        if (leftOut.Count > 0)
        {
            text.Append("---\n\nNot in this draft: ").Append(string.Join(", ", leftOut.Select(chapter => $"{chapter.Number}. {OneLine(chapter.Title)}"))).Append(".\n");
        }

        return text.ToString().TrimEnd() + "\n";
    }

    /// <summary>A time as m:ss, or h:mm:ss from an hour.</summary>
    /// <param name="seconds">The time in seconds.</param>
    /// <returns>The clock text.</returns>
    public static string Clock(double seconds)
    {
        var time = TimeSpan.FromSeconds(Math.Max(0, Math.Round(seconds)));
        return time.TotalHours >= 1
            ? string.Create(CultureInfo.InvariantCulture, $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{time.Minutes:00}:{time.Seconds:00}");
    }

    private static string OneLine(string text) => text.ReplaceLineEndings(" ").Replace("#", string.Empty, StringComparison.Ordinal).Trim();
}
