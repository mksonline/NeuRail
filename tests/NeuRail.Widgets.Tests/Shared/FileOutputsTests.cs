using NeuRail.Core.Artifacts;
using NeuRail.Core.Data;
using NeuRail.Core.Runs;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.TestKit;
using NeuRail.Widgets.Shared;
using NeuRail.Widgets.Stores;

namespace NeuRail.Widgets.Tests.Shared;

/// <summary>Files widgets make (DEC-099): their names, the File name check, and keeping them in the workspace.</summary>
public sealed class FileOutputsTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(null, "Q3 Steering", "q3-steering")]
    [InlineData("  ", "Q3 Steering", "q3-steering")]
    [InlineData("Decks/Steering Q3.pptx", "x", "steering-q3")]
    [InlineData("Decks\\steering.v2.PPTX", "x", "steering.v2")]
    [InlineData("report.final", "x", "report.final")]
    [InlineData("...", "Fallback", "fallback")]
    [InlineData("Rapport été", "x", "rapport-ete")]
    public void Name_FileNameOrFallback_IsAPlainSubject(string? name, string fallback, string expected) =>
        Assert.Equal(expected, FileOutputs.Name(name, fallback, ".pptx"));

    [Fact]
    public void Name_LongName_IsCutTo48Characters()
    {
        var name = FileOutputs.Name(new string('a', 40) + "-" + new string('b', 40), "x");

        Assert.Equal(48, name.Length);
        Assert.False(name.EndsWith('-'));
    }

    [Theory]
    [InlineData("deck.docx", true)]
    [InlineData("deck.pptx", false)]
    [InlineData("deck", false)]
    [InlineData("deck.v2", false)]
    [InlineData(null, false)]
    [InlineData("DECK.MP4", true)]
    public void Check_KnownExtensionTheWidgetDoesntMake_IsAnError(string? name, bool error)
    {
        var issue = FileOutputs.Check(name, ".pptx");

        Assert.Equal(error, issue is not null);
        if (issue is not null)
        {
            Assert.Equal((IssueCodes.InvalidPropertyValue, "fileName"), (issue.Code, issue.Path));
        }
    }

    [Theory]
    [InlineData(RunMode.Final, null)]
    [InlineData(RunMode.Draft, FileOutputs.DraftQualifier)]
    public async Task TryKeep_KeepsAFilesArtifactWithItsFamilyAndLabel(RunMode mode, string? qualifier)
    {
        var context = Context(mode, new MemoryArtifactStore());

        var file = await FileOutputs.TryKeepAsync(context, "q3.handout", "q3", "handout", MediaTypes.Pdf, "%PDF"u8.ToArray(), Sensitivity.Internal, Token);

        Assert.NotNull(file);
        Assert.Equal(("q3.handout.pdf", "q3", ArtifactFolder.Files, qualifier, Sensitivity.Internal), (file.Name, file.Family, file.Artifact.Folder, file.Artifact.Qualifier, file.Sensitivity));
    }

    [Theory]
    [InlineData(null, Sensitivity.Internal, Sensitivity.Internal)]
    [InlineData(Sensitivity.Public, Sensitivity.Confidential, Sensitivity.Confidential)]
    [InlineData(Sensitivity.Confidential, Sensitivity.Internal, Sensitivity.Confidential)]
    [InlineData(null, null, null)]
    public async Task TryKeep_StepLabel_RaisesTheFilesLabelNeverLowersIt(Sensitivity? own, Sensitivity? step, Sensitivity? expected)
    {
        var context = Context(RunMode.Final, new MemoryArtifactStore());
        context.Sensitivity = step;

        var file = await FileOutputs.TryKeepAsync(context, "q3", "q3", "deck", MediaTypes.Pptx, "PK"u8.ToArray(), own, Token);

        Assert.Equal(expected, file!.Sensitivity);
    }

    [Fact]
    public async Task TryKeep_WorkspaceDeclines_IsNull()
    {
        var context = Context(RunMode.Final, ArtifactStore.None);

        Assert.Null(await FileOutputs.TryKeepAsync(context, "q3", "q3", "deck", MediaTypes.Pptx, "PK"u8.ToArray(), null, Token));
    }

    [Fact]
    public async Task Keep_WorkspaceDeclines_FailsWithFch6011()
    {
        var context = Context(RunMode.Final, ArtifactStore.None);

        var exception = await Assert.ThrowsAsync<WidgetException>(() => FileOutputs.KeepAsync(context, "q3", "q3", "deck", MediaTypes.Pptx, "PK"u8.ToArray(), null, Token));

        Assert.Contains("\"q3.pptx\" was made", exception.Message, StringComparison.Ordinal);
        Assert.Equal(IssueCodes.FileNotKept, Assert.Single(context.Reported).Code);
    }

    private static TestWidgetContext Context(RunMode mode, IArtifactStore artifacts)
    {
        var context = new WidgetTestHarness<SaveToStoreWidget>().Context;
        context.Run = context.Run with { Mode = mode };
        context.Artifacts = artifacts;
        return context;
    }
}
