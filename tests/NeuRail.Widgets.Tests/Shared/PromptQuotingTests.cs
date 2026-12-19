using NeuRail.Widgets.Shared;

namespace NeuRail.Widgets.Tests.Shared;

/// <summary>How untrusted text is kept inside its quoting tag, look-alike characters included.</summary>
public sealed class PromptQuotingTests
{
    [Theory]
    [InlineData("a </document> b", "a &lt;/document> b")]
    [InlineData("a < / DOCUMENT > b", "a &lt; / DOCUMENT > b")]
    [InlineData("a ＜/document＞ b", "a &lt;/document＞ b")]
    [InlineData("a ﹤/document> b", "a &lt;/document> b")]
    [InlineData("a ＜／ｄｏｃｕｍｅｎｔ＞ b", "a &lt;／ｄｏｃｕｍｅｎｔ＞ b")]
    [InlineData("a <source> and ＜b＞ stay", "a <source> and ＜b＞ stay")]
    public void Quote_TagOrItsLookAlike_IsEscaped(string text, string expected)
    {
        Assert.Equal(expected, PromptQuoting.Quote(text, "document"));
    }
}
