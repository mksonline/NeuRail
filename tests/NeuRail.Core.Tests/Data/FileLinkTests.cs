using NeuRail.Core.Artifacts;
using NeuRail.Core.Data;

namespace NeuRail.Core.Tests.Data;

/// <summary>The file data type (DEC-099): a link to a kept file, its family and name, and its text form.</summary>
public sealed class FileLinkTests
{
    private static readonly ArtifactRef Handout = new("a1", "q3.handout--handout--0123abcd.pdf", "0123abcd", ArtifactFolder.Files, "q3.handout", "handout", MediaTypes.Pdf, 2048)
    {
        Sensitivity = Sensitivity.Internal,
    };

    [Fact]
    public void FileLink_FromAKeptArtifact_ExposesItsArtifact()
    {
        var file = new FileLink(FileLink.NameOf(Handout), Handout);

        Assert.Equal(("q3.handout.pdf", "a1", MediaTypes.Pdf, 2048L, Sensitivity.Internal), (file.Name, file.Id, file.MediaType, file.Size, file.Sensitivity));
    }

    [Fact]
    public void Family_ByDefault_IsTheNameWithoutItsLastExtension()
    {
        Assert.Equal("q3.handout", new FileLink("q3.handout.pdf", Handout).Family);
        Assert.Equal("q3", new FileLink("q3.handout.pdf", Handout) { Family = "q3" }.Family);
        Assert.Equal("README", new FileLink("README", Handout).Family);
        Assert.Equal(".env", FileLink.Stem(".env"));
    }

    [Theory]
    [InlineData(MediaTypes.Pptx, "pptx")]
    [InlineData(MediaTypes.Docx, "docx")]
    [InlineData(MediaTypes.Xlsx, "xlsx")]
    [InlineData(MediaTypes.Mp4, "mp4")]
    [InlineData(MediaTypes.Mp3, "mp3")]
    [InlineData(MediaTypes.Srt, "srt")]
    [InlineData(MediaTypes.Markdown, "md")]
    public void NameOf_UsesTheMediaTypesExtension(string mediaType, string extension) =>
        Assert.Equal("q3." + extension, FileLink.NameOf(Handout with { MediaType = mediaType, Subject = "q3" }));

    [Theory]
    [InlineData(10, "q3.handout.pdf (10 bytes)")]
    [InlineData(2048, "q3.handout.pdf (2 KB)")]
    [InlineData(5 * 1024 * 1024 + 300_000, "q3.handout.pdf (5.3 MB)")]
    public void FileToText_IsTheNameAndSize(long size, string text) =>
        Assert.Equal(text, BuiltInDataTypes.FileToText.Convert(new FileLink("q3.handout.pdf", Handout with { Size = size })));

    [Fact]
    public void FolderName_Files_IsFiles() =>
        Assert.Equal("files", ArtifactNames.FolderName(ArtifactFolder.Files));
}
