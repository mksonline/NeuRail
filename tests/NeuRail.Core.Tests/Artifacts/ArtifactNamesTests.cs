using NeuRail.Core.Artifacts;

namespace NeuRail.Core.Tests.Artifacts;

/// <summary>Artifact names (DEC-092, spec §3): readable, safe on every file system and bounded in length.</summary>
public sealed class ArtifactNamesTests
{
    private static readonly string Hash = ArtifactHash.OfText("x");

    [Theory]
    [InlineData("Acme Contract (v2).PDF", "acme-contract-v2-pdf")]
    [InlineData("Résumé", "resume")]
    [InlineData("  --  ", "item")]
    [InlineData("../../etc/passwd", "etc-passwd")]
    [InlineData(null, "item")]
    public void Slug_AnyText_IsSafe(string? text, string expected) => Assert.Equal(expected, ArtifactNames.Slug(text));

    [Fact]
    public void Slug_Long_IsCut() => Assert.Equal(24, ArtifactNames.Slug(new string('a', 100)).Length);

    [Fact]
    public void FileName_HasSubjectKindQualifierShortHashAndExtension()
    {
        Assert.Equal($"acme--facts--en-ca--{Hash[..8]}.json", ArtifactNames.FileName("acme", "facts", "en-ca", Hash, "application/json"));
        Assert.Equal($"summary--preview--{Hash[..8]}.svg", ArtifactNames.FileName("summary", "preview", null, Hash, "image/svg+xml"));
    }

    [Fact]
    public void FileName_LongSubject_StaysWithinTheBudget()
    {
        var name = ArtifactNames.FileName(new string('s', ArtifactNames.MaxSubjectLength), new string('k', ArtifactNames.MaxKindLength), new string('q', ArtifactNames.MaxKindLength), Hash, "application/json");

        Assert.True(name.Length <= ArtifactNames.MaxFileNameLength);
        Assert.EndsWith($"--{Hash[..8]}.json", name, StringComparison.Ordinal);
    }

    [Fact]
    public void DisplayId_LeavesOutTheMainWorkflow()
    {
        Assert.Equal($"reports/extract/facts/acme@{Hash[..8]}", ArtifactNames.DisplayId("reports", "main", "extract", "facts", "acme", Hash));
        Assert.Equal($"reports:intake/extract/facts/acme@{Hash[..8]}", ArtifactNames.DisplayId("reports", "intake", "extract", "facts", "acme", Hash));
    }

    [Theory]
    [InlineData(ArtifactFolder.Sources, "sources")]
    [InlineData(ArtifactFolder.Inferences, "inferences")]
    [InlineData(ArtifactFolder.Renders, "renders")]
    [InlineData(ArtifactFolder.Packages, "packages")]
    public void FolderName_IsTheFolder(ArtifactFolder folder, string expected) => Assert.Equal(expected, ArtifactNames.FolderName(folder));

    [Fact]
    public void Problem_GoodDraft_IsNull() =>
        Assert.Null(ArtifactNames.Problem(ArtifactDraft.Text(ArtifactFolder.Renders, "slide-03.chart-1", "preview", "<svg/>", "image/svg+xml")));

    [Theory]
    [InlineData("Acme", "facts", null, "text/plain")]
    [InlineData("../acme", "facts", null, "text/plain")]
    [InlineData("acme", "Facts", null, "text/plain")]
    [InlineData("acme", "facts.v2", null, "text/plain")]
    [InlineData("acme", "facts", "en_CA", "text/plain")]
    [InlineData("acme", "facts", null, "text")]
    public void Problem_BadName_SaysWhat(string subject, string kind, string? qualifier, string mediaType)
    {
        var draft = ArtifactDraft.Text(ArtifactFolder.Sources, subject, kind, "x", mediaType) with { Qualifier = qualifier };

        Assert.NotNull(ArtifactNames.Problem(draft));
    }

    [Fact]
    public void Problem_UnknownFolder_SaysWhat() =>
        Assert.NotNull(ArtifactNames.Problem(ArtifactDraft.Text((ArtifactFolder)42, "acme", "facts", "x")));

    [Theory]
    [InlineData("application/json", "json")]
    [InlineData("image/svg+xml", "svg")]
    [InlineData("text/plain", "txt")]
    [InlineData("text/markdown", "md")]
    [InlineData("text/csv", "csv")]
    [InlineData("image/png", "png")]
    [InlineData("image/jpeg", "jpg")]
    [InlineData("application/pdf", "pdf")]
    [InlineData("audio/mpeg", "mp3")]
    [InlineData("video/mp4", "mp4")]
    [InlineData("application/x-unknown", "bin")]
    public void Extension_KnownType_IsItsExtension(string mediaType, string expected) => Assert.Equal(expected, ArtifactNames.Extension(mediaType));

    [Theory]
    [InlineData("parsed", true)]
    [InlineData("en-ca", true)]
    [InlineData("-parsed", false)]
    [InlineData("parsed-", false)]
    [InlineData("par--sed", false)]
    [InlineData("par.sed", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsKind_Text_FollowsTheRules(string? text, bool expected) => Assert.Equal(expected, ArtifactNames.IsKind(text));

    [Theory]
    [InlineData("slide-03.chart-1", true)]
    [InlineData("a.b", true)]
    [InlineData(".hidden", false)]
    [InlineData("a..b", false)]
    [InlineData("a.-b", false)]
    [InlineData("a.", false)]
    [InlineData("A", false)]
    public void IsSubject_Text_FollowsTheRules(string text, bool expected) => Assert.Equal(expected, ArtifactNames.IsSubject(text));

    [Fact]
    public void IsSubject_TooLong_IsFalse() => Assert.False(ArtifactNames.IsSubject(new string('a', ArtifactNames.MaxSubjectLength + 1)));

    [Theory]
    [InlineData("text/markdown", true)]
    [InlineData("application/json", true)]
    [InlineData("image/svg+xml", true)]
    [InlineData("image/png", false)]
    public void IsText_MediaType_SaysWhetherItIsScanned(string mediaType, bool expected) => Assert.Equal(expected, ArtifactNames.IsText(mediaType));

    [Theory]
    [InlineData("/json")]
    [InlineData("application/")]
    [InlineData("a/b/c")]
    [InlineData("Application/JSON")]
    [InlineData("ab")]
    public void Problem_BadMediaType_SaysWhat(string mediaType) =>
        Assert.NotNull(ArtifactNames.Problem(ArtifactDraft.Text(ArtifactFolder.Sources, "acme", "parsed", "x", mediaType)));

    [Fact]
    public void FileName_SubjectCutAtADash_DropsTheDash()
    {
        var subject = new string('a', 97) + "-" + new string('b', 30); // the cut falls right after the dash

        var name = ArtifactNames.FileName(subject, "facts", null, Hash, "application/json");

        Assert.DoesNotContain("---", name, StringComparison.Ordinal);
        Assert.True(name.Length <= ArtifactNames.MaxFileNameLength);
    }

    [Fact]
    public void FolderName_UnknownFolder_Throws() => Assert.Throws<ArgumentOutOfRangeException>(() => ArtifactNames.FolderName((ArtifactFolder)42));

    [Fact]
    public void Slug_ZeroLength_Throws() => Assert.Throws<ArgumentOutOfRangeException>(() => ArtifactNames.Slug("a", 0));
}
