using NeuRail.Core.Artifacts;
using NeuRail.Core.Data;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Runs;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.TestKit;
using NeuRail.Widgets.Stores;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Tests.Stores;

/// <summary>Save to Store adds its text, or files other widgets kept, as new files, never overwriting one (R1.40, DEC-099).</summary>
public sealed class SaveToStoreWidgetTests
{
    [Fact]
    public void Widget_Configured_RoundTripsThroughJson() =>
        WidgetAssert.RoundTrips<SaveToStoreWidget>(w =>
        {
            w.Store = "$store:Reports";
            w.Path = "summaries/summary.md";
            w.IfExists = ExistingFile.Stop;
        });

    private readonly FakeDocumentStores _stores = new();
    private readonly MemoryArtifactStore _artifacts = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void Descriptor_Always_DescribesAStoreSink()
    {
        var descriptor = WidgetDescriptor.Create(typeof(SaveToStoreWidget));

        Assert.Equal(("flowchemy.save-to-store", "Outputs"), (descriptor.TypeId, descriptor.Category));
        Assert.Equal([("text", "text", false, false), ("files", "file", false, true)], descriptor.Inputs.Select(port => (port.Id, port.DataType, port.Required, port.Multiple)));
        Assert.Equal(["savedPath"], descriptor.Outputs.Select(port => port.Id));
        Assert.Equal(
            [("store", Editors.Store, true), ("path", Editors.Path, false), ("ifExists", Editors.Select, false)],
            descriptor.Properties.Select(property => (property.Id, property.Editor, property.Required)));
    }

    [Fact]
    public async Task Execute_NewName_AddsTheText()
    {
        var harness = Harness("summaries/summary.md").WithInput(w => w.Text, "Hello");

        await harness.RunAsync(Token);

        Assert.Equal(("Reports", "summaries/summary.md", "Hello"), Assert.Single(_stores.Added));
        Assert.Equal("summaries/summary.md", harness.Output(w => w.SavedPath));
    }

    [Fact]
    public async Task Execute_NameTaken_AddsTheNextNumber()
    {
        _stores.Files["summary.md"] = "old";
        _stores.Files["summary (2).md"] = "old";
        var harness = Harness("/summary.md").WithInput(w => w.Text, "new");

        await harness.RunAsync(Token);

        Assert.Equal("summary (3).md", harness.Output(w => w.SavedPath));
        Assert.Equal("old", _stores.Files["summary.md"]);
    }

    [Fact]
    public async Task Execute_NameTakenAndStop_FailsWithoutWriting()
    {
        _stores.Files["summary.md"] = "old";
        var harness = Harness("summary.md", ExistingFile.Stop).WithInput(w => w.Text, "new");

        var exception = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Equal("\"summary.md\" already exists in \"Reports\".", exception.Message);
        Assert.Empty(_stores.Added);
    }

    [Fact]
    public async Task Execute_FolderNotListedYet_TriesTheNameAsIs()
    {
        var harness = Harness("new/summary").WithInput(w => w.Text, "x");

        await harness.RunAsync(Token);

        Assert.Equal("new/summary", harness.Output(w => w.SavedPath));
    }

    [Theory]
    [InlineData("Reports")]
    [InlineData("$store:A and $store:B")]
    public void Validate_StoreNotOneReference_IsAnError(string store)
    {
        var issue = Assert.Single(new SaveToStoreWidget { Store = store, Path = "a.md" }.Validate());

        Assert.Equal((IssueCodes.InvalidPropertyValue, "store"), (issue.Code, issue.Path));
    }

    [Fact]
    public void Validate_OneReference_IsFine() =>
        Assert.Empty(new SaveToStoreWidget { Store = " $store:Reports ", Path = "a.md" }.Validate());

    [Fact]
    public async Task Execute_Files_SavesEachFamilyUnderItsNameInThePathFolder()
    {
        var deck = await KeepAsync("q3", "q3", MediaTypes.Pptx, "deck");
        var handout = await KeepAsync("q3.handout", "q3", MediaTypes.Pdf, "handout");
        var notes = await KeepAsync("notes", "notes", MediaTypes.Markdown, "notes");
        var harness = Harness("Decks/").WithInput(w => w.Files, deck).WithInput(w => w.Files, handout).WithInput(w => w.Files, notes);

        await harness.RunAsync(Token);

        Assert.Equal(["Decks/q3.pptx", "Decks/q3.handout.pdf", "Decks/notes.md"], _stores.Added.Select(added => added.Path));
        Assert.Equal(("deck", "handout"), (_stores.Files["Decks/q3.pptx"], _stores.Files["Decks/q3.handout.pdf"]));
        Assert.Equal("Decks/q3.pptx", harness.Output(w => w.SavedPath));
        Assert.Equal("Decks/q3.pptx, Decks/q3.handout.pdf, Decks/notes.md", Assert.Single(harness.Published).Title);
    }

    [Fact]
    public async Task Execute_OneFamilyAndAPathWithItsExtension_RenamesTheFamily()
    {
        var deck = await KeepAsync("q3", "q3", MediaTypes.Pptx, "deck");
        var handout = await KeepAsync("q3.handout", "q3", MediaTypes.Pdf, "handout");
        var harness = Harness("Decks/Steering Q3.pptx").WithInput(w => w.Files, deck).WithInput(w => w.Files, handout);

        await harness.RunAsync(Token);

        Assert.Equal(["Decks/Steering Q3.pptx", "Decks/Steering Q3.handout.pdf"], _stores.Added.Select(added => added.Path));
    }

    [Fact]
    public async Task Execute_TwoFamiliesAndAPathWithAnExtension_UsesThePathAsAFolder()
    {
        var deck = await KeepAsync("q3", "q3", MediaTypes.Pptx, "deck");
        var other = await KeepAsync("q4", "q4", MediaTypes.Pptx, "other");
        var harness = Harness("x.pptx").WithInput(w => w.Files, deck).WithInput(w => w.Files, other);

        await harness.RunAsync(Token);

        Assert.Equal(["x.pptx/q3.pptx", "x.pptx/q4.pptx"], _stores.Added.Select(added => added.Path));
    }

    [Fact]
    public async Task Execute_AFileOfTheFamilyTaken_NumbersTheWholeFamily()
    {
        _stores.Files["q3.handout.pdf"] = "old";
        var harness = Harness(string.Empty)
            .WithInput(w => w.Files, await KeepAsync("q3", "q3", MediaTypes.Pptx, "deck"))
            .WithInput(w => w.Files, await KeepAsync("q3.handout", "q3", MediaTypes.Pdf, "handout"));

        await harness.RunAsync(Token);

        Assert.Equal(["q3 (2).pptx", "q3 (2).handout.pdf"], _stores.Added.Select(added => added.Path));
        Assert.Equal("old", _stores.Files["q3.handout.pdf"]);
    }

    [Fact]
    public async Task Execute_FileTakenAndStop_FailsWithoutWriting()
    {
        _stores.Files["q3.pptx"] = "old";
        var harness = Harness(string.Empty, ExistingFile.Stop).WithInput(w => w.Files, await KeepAsync("q3", "q3", MediaTypes.Pptx, "deck"));

        var failure = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains("already exists", failure.Message, StringComparison.Ordinal);
        Assert.Empty(_stores.Added);
    }

    [Fact]
    public async Task Execute_FilesInADraftRun_GetDraftNames()
    {
        var harness = Harness(string.Empty).WithInput(w => w.Files, await KeepAsync("q3", "q3", MediaTypes.Pptx, "deck"));
        harness.Context.Run = harness.Context.Run with { Mode = RunMode.Draft };

        await harness.RunAsync(Token);

        Assert.Equal("q3.draft.pptx", Assert.Single(_stores.Added).Path);
    }

    [Theory]
    [InlineData(Sensitivity.Confidential, Sensitivity.Internal)]
    [InlineData(Sensitivity.Internal, Sensitivity.Public)]
    [InlineData(Sensitivity.Internal, null)]
    public async Task Execute_FileAboveTheStoresLabel_IsRefusedWithFch5015(Sensitivity file, Sensitivity? store)
    {
        _stores.Label = store;
        var harness = Harness(string.Empty).WithInput(w => w.Files, await KeepAsync("q3", "q3", MediaTypes.Pptx, "deck", file));

        var failure = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains("can't go into \"Reports\"", failure.Message, StringComparison.Ordinal);
        Assert.Equal(IssueCodes.FileAboveStoreLabel, Assert.Single(harness.Context.Reported).Code);
        Assert.Empty(_stores.Added);
    }

    [Theory]
    [InlineData(Sensitivity.Confidential, Sensitivity.Confidential)]
    [InlineData(Sensitivity.Internal, Sensitivity.Confidential)]
    [InlineData(Sensitivity.Public, null)]
    public async Task Execute_FileAtOrBelowTheStoresLabel_IsSaved(Sensitivity file, Sensitivity? store)
    {
        _stores.Label = store;
        var harness = Harness(string.Empty).WithInput(w => w.Files, await KeepAsync("q3", "q3", MediaTypes.Pptx, "deck", file));

        await harness.RunAsync(Token);

        Assert.Single(_stores.Added);
    }

    [Fact]
    public async Task Execute_FileGoneFromTheWorkspace_FailsWithFch6010()
    {
        var gone = new FileLink("q3.pptx", new ArtifactRef(Guid.NewGuid().ToString(), "q3--deck--00000000.pptx", "h", ArtifactFolder.Files, "q3", "deck", MediaTypes.Pptx, 4));
        var harness = Harness(string.Empty).WithInput(w => w.Files, gone);

        var failure = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains("isn't in this project's workspace", failure.Message, StringComparison.Ordinal);
        Assert.Equal(IssueCodes.FileLinkBroken, Assert.Single(harness.Context.Reported).Code);
    }

    [Fact]
    public async Task Execute_TextAndFiles_Fails()
    {
        var harness = Harness("a.md").WithInput(w => w.Text, "x").WithInput(w => w.Files, await KeepAsync("q3", "q3", MediaTypes.Pptx, "deck"));

        var failure = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains("both text and files", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_TooManyFiles_Fails()
    {
        var harness = Harness(string.Empty);
        var file = await KeepAsync("q3", "q3", MediaTypes.Pptx, "deck");
        for (var i = 0; i <= SaveToStoreWidget.MaxFiles; i++)
        {
            harness.WithInput(w => w.Files, file);
        }

        var failure = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains($"at most {SaveToStoreWidget.MaxFiles} files", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_NothingLinked_Fails() =>
        Assert.Contains("got nothing to save", (await Assert.ThrowsAsync<WidgetException>(() => Harness("a.md").RunAsync(Token))).Message, StringComparison.Ordinal);

    [Fact]
    public async Task Execute_TextWithoutAPath_Fails() =>
        await Assert.ThrowsAsync<WidgetException>(() => Harness(string.Empty).WithInput(w => w.Text, "x").RunAsync(Token));

    [Fact]
    public async Task Execute_PlanPreviewWithNothing_SavesNothing()
    {
        var harness = Harness(string.Empty);
        harness.Context.Run = harness.Context.Run with { Mode = RunMode.PlanPreview };

        await harness.RunAsync(Token);

        Assert.Empty(_stores.Added);
        Assert.Equal("Plan preview: nothing to save", Assert.Single(harness.Published).Title);
    }

    private async Task<FileLink> KeepAsync(string subject, string family, string mediaType, string text, Sensitivity? sensitivity = null)
    {
        var kept = (await _artifacts.PutAsync(ArtifactDraft.Text(ArtifactFolder.Files, subject, "file", text, mediaType) with { Sensitivity = sensitivity }, Token))!;
        return new FileLink(FileLink.NameOf(kept), kept) { Family = family };
    }

    private WidgetTestHarness<SaveToStoreWidget> Harness(string path, ExistingFile ifExists = ExistingFile.AddNumber)
    {
        var harness = new WidgetTestHarness<SaveToStoreWidget>(
            w =>
            {
                w.Store = "$store:Reports";
                w.Path = path;
                w.IfExists = ifExists;
            },
            services => services.AddSingleton<IDocumentStores>(_stores));
        harness.Context.Artifacts = _artifacts;
        return harness;
    }
}
