namespace NeuRail.Core.Artifacts;

/// <summary>The media types of the files NeuRail's widgets make (DEC-099), in one place for writers and readers.</summary>
public static class MediaTypes
{
    /// <summary>A PowerPoint deck.</summary>
    public const string Pptx = "application/vnd.openxmlformats-officedocument.presentationml.presentation";

    /// <summary>A Word document.</summary>
    public const string Docx = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";

    /// <summary>An Excel workbook.</summary>
    public const string Xlsx = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    /// <summary>A PDF document.</summary>
    public const string Pdf = "application/pdf";

    /// <summary>Markdown text.</summary>
    public const string Markdown = "text/markdown";

    /// <summary>Comma-separated values.</summary>
    public const string Csv = "text/csv";

    /// <summary>An MPEG-4 video.</summary>
    public const string Mp4 = "video/mp4";

    /// <summary>An MP3 audio file.</summary>
    public const string Mp3 = "audio/mpeg";

    /// <summary>SubRip captions.</summary>
    public const string Srt = "application/x-subrip";

    /// <summary>JSON.</summary>
    public const string Json = "application/json";
}
