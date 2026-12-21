using NeuRail.Core.Widgets;

namespace NeuRail.Core.Tests.Widgets;

public sealed class ReferenceTests
{
    [Fact]
    public void CredentialRef_NameOrNothing_ReportsEmptiness()
    {
        Assert.Equal("Local Ollama", new CredentialRef("Local Ollama").ToString());
        Assert.False(new CredentialRef("Local Ollama").IsEmpty);
        Assert.Equal(string.Empty, default(CredentialRef).ToString());
        Assert.True(default(CredentialRef).IsEmpty);
        Assert.True(new CredentialRef(" ").IsEmpty);
    }

    [Fact]
    public void FileRef_IdOrNothing_ReportsEmptiness()
    {
        Assert.False(new FileRef("file-1", "sample.md").IsEmpty);
        Assert.True(default(FileRef).IsEmpty);
    }
}
