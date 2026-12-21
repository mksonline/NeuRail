using Microsoft.AspNetCore.Http;
using NeuRail.Web.Api;

namespace NeuRail.Web.Tests.Api;

/// <summary>The upload file-name helper shared by the file and Document Store endpoints.</summary>
public sealed class FileNameOfTests
{
    [Theory]
    [InlineData("b.txt", "b.txt")]
    [InlineData("a/b.txt", "b.txt")]
    [InlineData(@"a\b.txt", "b.txt")]
    [InlineData(@"C:\Users\x\b.txt", "b.txt")]
    public void FileNameOf_PathFromTheBrowser_KeepsOnlyTheName(string sent, string expected) =>
        Assert.Equal(expected, FileEndpoints.FileNameOf(new FormFile(Stream.Null, 0, 0, "file", sent)));

    [Fact]
    public void FileNameOf_NoFile_IsEmpty() => Assert.Equal(string.Empty, FileEndpoints.FileNameOf(null));
}
