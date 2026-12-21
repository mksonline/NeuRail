using System.Text;
using NeuRail.Infrastructure.Parsers;

namespace NeuRail.Infrastructure.Tests.Parsers;

/// <summary>The web page parser (M13.3): headings, paragraphs, lists, tables, pictures and code as Markdown; scripts, navigation and addresses left out.</summary>
public sealed class HtmlDocumentParserTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Parse_Page_BecomesMarkdown()
    {
        const string html = """
            <!DOCTYPE html>
            <html><head><title>Ignored &amp; title</title><style>p { color: red }</style><script>alert("x")</script></head>
            <body>
            <nav><a href="/">Home</a></nav>
            <h1>Field   report</h1>
            <!-- a comment -->
            <p>Visits rose <b>20%</b> &mdash; see <a href="https://example.com/x">the site</a>.<br>Next line.</p>
            <ul><li>First</li><li>Second<ul><li>Inner</li></ul></li></ul>
            <table><caption>Table 1: Visits</caption><tr><th>Region</th><th>Visits</th></tr><tr><td>North</td><td>12</td></tr></table>
            <img src="map.png" alt="A map of the regions"><img src="spacer.gif" alt="">
            <pre><code class="language-csharp">var x = 1 &lt; 2;
            Console.WriteLine(x);</code></pre>
            <footer>Copyright</footer>
            </body></html>
            """;

        var document = await new HtmlDocumentParser().ParseAsync(new MemoryStream(Encoding.UTF8.GetBytes(html)), "page.html", Token);

        Assert.Equal(
            """
            # Field report

            Visits rose 20% — see the site.
            Next line.

            - First
            - Second
              - Inner

            Table 1: Visits

            | Region | Visits |
            | --- | --- |
            | North | 12 |

            ![A map of the regions]()

            ```csharp
            var x = 1 < 2;
            Console.WriteLine(x);
            ```
            """.ReplaceLineEndings("\n"),
            document.Content);
    }

    [Fact]
    public void Convert_NoHeading_UsesTheTitle() =>
        Assert.Equal("# Notes\n\nHello world", HtmlDocumentParser.Convert("<title>Notes</title><p>Hello <i>world</i></p>", 1000));

    [Fact]
    public void Convert_BrokenMarkup_StaysText() =>
        Assert.Equal("a < b and c\n\nd", HtmlDocumentParser.Convert("a < b and c<p>d<script>never closed", 1000));

    [Fact]
    public void Convert_LongPage_IsCutWithANote() =>
        Assert.EndsWith("the rest was not read.]", HtmlDocumentParser.Convert("<p>" + new string('x', 200) + "</p>", 50), StringComparison.Ordinal);

    [Fact]
    public void Attribute_ReadsQuotedAndBareValues()
    {
        Assert.Equal("a b", HtmlDocumentParser.Attribute(" alt=\"a b\" src=x", "alt"));
        Assert.Equal("x", HtmlDocumentParser.Attribute(" alt=\"a b\" src=x", "src"));
        Assert.Null(HtmlDocumentParser.Attribute(" data-alt='q'", "alt"));
    }
}
