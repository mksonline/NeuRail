using NeuRail.Core.References;

namespace NeuRail.Core.Tests.References;

/// <summary>
/// The shared reference parser (owner decisions Q18, Q19), shown with <c>$var:</c>: references are told from plain text
/// by the reserved sign, the name runs to the first character that can't be in a name, and a sign without a valid name
/// is an error, never text. <c>$api:</c> follows the same rules.
/// </summary>
public sealed class ReferenceSyntaxTests
{
    [Fact]
    public void Tokenize_EmptyText_HasNoParts()
    {
        Assert.Empty(ReferenceSyntax.Variable.Tokenize(string.Empty));
    }

    [Fact]
    public void Tokenize_PlainText_IsOneTextPart()
    {
        var token = Assert.Single(ReferenceSyntax.Variable.Tokenize("Hello World, $5 and var: are plain."));

        Assert.Equal(new ReferenceToken(ReferenceTokenKind.Text, 0, 35, null), token);
    }

    [Fact]
    public void Tokenize_ReferenceInText_SplitsTextReferenceText()
    {
        var tokens = ReferenceSyntax.Variable.Tokenize("Hello $var:Audience!");

        Assert.Equal(
            [
                new ReferenceToken(ReferenceTokenKind.Text, 0, 6, null),
                new ReferenceToken(ReferenceTokenKind.Reference, 6, 13, "Audience"),
                new ReferenceToken(ReferenceTokenKind.Text, 19, 1, null),
            ],
            tokens);
    }

    [Fact]
    public void Tokenize_WholeTextIsAReference_IsOneReference()
    {
        var token = Assert.Single(ReferenceSyntax.Variable.Tokenize("$var:max_tokens_2"));

        Assert.Equal(new ReferenceToken(ReferenceTokenKind.Reference, 0, 17, "max_tokens_2"), token);
    }

    [Theory]
    [InlineData("$var:Name.", "Name")]
    [InlineData("$var:Name-x", "Name")]
    [InlineData("$var:Name Name", "Name")]
    [InlineData("$var:Näme", "N")]
    [InlineData("$var:_x$var:", "_x")]
    public void Tokenize_NameEndsAtTheFirstOtherCharacter(string text, string name)
    {
        Assert.Equal(name, ReferenceSyntax.Variable.Tokenize(text)[0].Name);
    }

    [Fact]
    public void Tokenize_TwoReferencesSideBySide_AreTwoReferences()
    {
        var tokens = ReferenceSyntax.Variable.Tokenize("$var:A$var:B");

        Assert.Equal(["A", "B"], tokens.Select(token => token.Name));
        Assert.All(tokens, token => Assert.Equal(ReferenceTokenKind.Reference, token.Kind));
    }

    [Theory]
    [InlineData("$VAR:Audience")]
    [InlineData("$Var:Audience")]
    public void Tokenize_SignInAnyCase_IsAReference(string text)
    {
        var token = Assert.Single(ReferenceSyntax.Variable.Tokenize(text));

        Assert.Equal((ReferenceTokenKind.Reference, "Audience"), (token.Kind, token.Name));
    }

    [Theory]
    [InlineData("Cost: $var:", 6, 5)]
    [InlineData("$var: Audience", 0, 5)]
    [InlineData("$var:1st", 0, 8)]
    [InlineData("$var:$var:A", 0, 5)]
    public void Tokenize_SignWithoutAValidName_IsInvalidNotText(string text, int start, int length)
    {
        var invalid = Assert.Single(ReferenceSyntax.Variable.Tokenize(text), token => token.Kind == ReferenceTokenKind.Invalid);

        Assert.Equal((start, length, (string?)null), (invalid.Start, invalid.Length, invalid.Name));
    }

    [Fact]
    public void Tokenize_NameLongerThanTheLimit_IsInvalid()
    {
        var text = "$var:" + new string('a', ReferenceNames.MaxLength + 1);

        var token = Assert.Single(ReferenceSyntax.Variable.Tokenize(text));

        Assert.Equal((ReferenceTokenKind.Invalid, text.Length), (token.Kind, token.Length));
    }

    [Fact]
    public void Tokenize_Parts_CoverTheWholeText()
    {
        const string text = "a $var:B c $var: d $var:E";

        var tokens = ReferenceSyntax.Variable.Tokenize(text);

        Assert.Equal(text, string.Concat(tokens.Select(token => text.Substring(token.Start, token.Length))));
    }

    [Fact]
    public void ReferencedNames_RepeatsAndCases_EachNameOnceAsFirstWritten()
    {
        Assert.Equal(["Audience", "Tone"], ReferenceSyntax.Variable.ReferencedNames("$var:Audience $var:Tone $var:audience $var:1 $var:"));
    }

    [Theory]
    [InlineData("plain", false)]
    [InlineData("a $VAR: b", true)]
    [InlineData("$var:x", true)]
    public void HasReferences_FindsTheSignInAnyCase(string text, bool expected)
    {
        Assert.Equal(expected, ReferenceSyntax.Variable.HasReferences(text));
    }

    [Theory]
    [InlineData("Hi $var:audience", true)]
    [InlineData("Hi $var:Audiences", false)]
    [InlineData("Hi Audience", false)]
    public void RefersTo_MatchesTheWholeNameIgnoringCase(string text, bool expected)
    {
        Assert.Equal(expected, ReferenceSyntax.Variable.RefersTo(text, "Audience"));
    }

    [Theory]
    [InlineData("Audience", true)]
    [InlineData("_private", true)]
    [InlineData("max_tokens_2", true)]
    [InlineData("1st", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("has space", false)]
    [InlineData("dash-ed", false)]
    [InlineData("Näme", false)]
    public void IsValid_FollowsTheNameRule(string? name, bool expected)
    {
        Assert.Equal(expected, ReferenceNames.IsValid(name));
    }

    [Fact]
    public void IsValid_NameAtTheLimit_IsValidAndOneMoreIsNot()
    {
        Assert.True(ReferenceNames.IsValid(new string('a', ReferenceNames.MaxLength)));
        Assert.False(ReferenceNames.IsValid(new string('a', ReferenceNames.MaxLength + 1)));
    }

    [Fact]
    public void ApiKey_FollowsTheSameRules()
    {
        var tokens = ReferenceSyntax.ApiKey.Tokenize("Bearer $API:OpenAIKey and $api:1");

        Assert.Equal(
            [
                new ReferenceToken(ReferenceTokenKind.Text, 0, 7, null),
                new ReferenceToken(ReferenceTokenKind.Reference, 7, 14, "OpenAIKey"),
                new ReferenceToken(ReferenceTokenKind.Text, 21, 5, null),
                new ReferenceToken(ReferenceTokenKind.Invalid, 26, 6, null),
            ],
            tokens);
    }

    [Fact]
    public void Store_EndsTheNameAtTheFirstOtherCharacter()
    {
        var tokens = ReferenceSyntax.Store.Tokenize("$store:Docs/2026/offer.md");

        Assert.Equal(
            [
                new ReferenceToken(ReferenceTokenKind.Reference, 0, 11, "Docs"),
                new ReferenceToken(ReferenceTokenKind.Text, 11, 14, null),
            ],
            tokens);
    }

    [Fact]
    public void Syntaxes_SeeOnlyTheirOwnSign()
    {
        const string text = "$var:Audience $api:Key";

        Assert.Equal(["Audience"], ReferenceSyntax.Variable.ReferencedNames(text));
        Assert.Equal(["Key"], ReferenceSyntax.ApiKey.ReferencedNames(text));
        Assert.False(ReferenceSyntax.ApiKey.RefersTo(text, "Audience"));
    }

    [Theory]
    [InlineData("plain", null)]
    [InlineData("a $VAR:x", "$var:")]
    [InlineData("a $Api:x", "$api:")]
    [InlineData("$api:x $var:y", "$var:")]
    [InlineData("in $STORE:Docs", "$store:")]
    public void FindAny_GivesTheFirstSignInTheOrderOfAll(string text, string? expected)
    {
        Assert.Equal(expected, ReferenceSyntax.FindAny(text)?.Prefix);
    }

    [Fact]
    public void All_HasBothSignsWithTheirWords()
    {
        Assert.Equal(
            [("$var:", "variable"), ("$api:", "API key"), ("$store:", "document store"), ("$onto:", "ontology")],
            ReferenceSyntax.All.Select(syntax => (syntax.Prefix, syntax.Resource)));
    }

    [Fact]
    public void Reference_WritesTheSignAndTheName()
    {
        Assert.Equal("$api:OpenAIKey", ReferenceSyntax.ApiKey.Reference("OpenAIKey"));
        Assert.Equal("$var:", ReferenceSyntax.Variable.ToString());
    }

    [Fact]
    public void Arguments_NullIsRefused()
    {
        Assert.Throws<ArgumentNullException>(() => ReferenceSyntax.FindAny(null!));
        Assert.Throws<ArgumentNullException>(() => ReferenceSyntax.ApiKey.Reference(null!));
        Assert.Throws<ArgumentNullException>(() => ReferenceSyntax.ApiKey.Tokenize(null!));
        Assert.Throws<ArgumentNullException>(() => ReferenceSyntax.ApiKey.HasReferences(null!));
    }
}
