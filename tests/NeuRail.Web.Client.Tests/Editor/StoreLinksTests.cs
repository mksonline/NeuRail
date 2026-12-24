using NeuRail.Web.Client.Editor;

namespace NeuRail.Web.Client.Tests.Editor;

/// <summary>The files of a store a table's text names (R6.13): each a link that downloads it.</summary>
public sealed class StoreLinksTests
{
    private static IEnumerable<string?> Links(string text) => StoreLinks.Pieces(text).Where(piece => piece.Address is not null).Select(piece => piece.Address);

    [Fact]
    public void Pieces_AFilesCell_LinksToItsDownload()
    {
        const string Text = "Hr · 2 rows · name (text), photo (text)\n\n| name | photo |\n|---|---|\n| Elena | $store:HR/photos/101 b.jpg |\n| Tom | $store:HR/photos/102.jpg |";

        var pieces = StoreLinks.Pieces(Text);

        Assert.Equal(Text, string.Concat(pieces.Select(piece => piece.Text)));
        Assert.Equal(["api/v1/store-files?store=HR&path=photos%2F101%20b.jpg", "api/v1/store-files?store=HR&path=photos%2F102.jpg"], Links(Text));
    }

    [Theory]
    [InlineData("| Elena | •••• |")]
    [InlineData("| Elena | see $store:HR/photos/101.jpg |")]
    [InlineData("| Elena | $store:HR/photos/101.jp…")]
    [InlineData("| $store:HR |")]
    [InlineData("| $store:HR/ |")]
    [InlineData("| $store:HR/people.csv |")]
    [InlineData("| $store:HR/a/$store:Other/b.jpg |")]
    [InlineData("| $var:HR/photos/101.jpg |")]
    [InlineData("$store:HR/photos/101.jpg")]
    [InlineData("")]
    public void Pieces_AnythingElse_IsText(string text)
    {
        Assert.Empty(Links(text));
        Assert.Equal(text, string.Concat(StoreLinks.Pieces(text).Select(piece => piece.Text)));
    }
}
