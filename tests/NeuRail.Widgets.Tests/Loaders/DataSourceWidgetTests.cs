using NeuRail.Core.Data;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.TestKit;
using NeuRail.Widgets.Loaders;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Tests.Loaders;

/// <summary>Data Source (R2.3): Knowledge names what to search; Documents loads the files.</summary>
public sealed class DataSourceWidgetTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Execute_Folder_GivesKnowledgeAndTheFolderFilesThatPassTheFilter()
    {
        var stores = new FakeDocumentStores { Files = { ["2026/a.md"] = "A", ["2026/b.txt"] = "B", ["2026/sub/c.md"] = "C", ["other.md"] = "O" } };
        var harness = Harness(stores, w =>
        {
            w.Store = "$store:Contracts";
            w.Path = "/2026/";
            w.FileTypes = "MD";
        });

        await harness.RunAsync(Token);

        Assert.Equal(new Knowledge("Contracts", "2026", [".md"]), harness.Output(w => w.Knowledge), KnowledgeComparer.Instance);
        Assert.Equal(["2026/a.md"], harness.Output(w => w.Documents)!.Select(document => document.Name));
    }

    [Fact]
    public async Task Execute_NoFilter_LoadsEveryReadableFile()
    {
        var harness = Harness(new FakeDocumentStores { Files = { ["a.md"] = "A", ["b.txt"] = "B" } }, w => w.Store = "$store:Docs");

        await harness.RunAsync(Token);

        Assert.Equal(2, harness.Output(w => w.Documents)!.Count);
        Assert.Empty(harness.Output(w => w.Knowledge)!.FileTypes);
    }

    [Fact]
    public async Task Execute_OnlyKnowledgeLinked_ReadsNoFile()
    {
        var stores = new FakeDocumentStores { Files = { ["a.md"] = "A" } };
        var harness = Harness(stores, w => w.Store = "$store:Docs");
        harness.Context.LinkedOutputs = new HashSet<string> { "knowledge" };

        await harness.RunAsync(Token);

        Assert.NotNull(harness.Output(w => w.Knowledge));
        Assert.False(harness.Context.TryGetOutput(harness.Widget.Documents, out _));
        Assert.Equal(0, stores.Reads);
    }

    [Theory]
    [InlineData("Docs", "store")]
    [InlineData("$store:A $store:B", "store")]
    public void Validate_StoreNotOneReference_IsAnError(string store, string path)
    {
        var issue = Assert.Single(new DataSourceWidget { Store = store }.Validate());

        Assert.Equal((IssueCodes.InvalidPropertyValue, path), (issue.Code, issue.Path));
    }

    [Theory]
    [InlineData(".pdf, .pptx", 0)]
    [InlineData("pdf;docx", 0)]
    [InlineData(".p-d-f", 1)]
    [InlineData(".", 1)]
    public void Validate_FileTypes_AreExtensions(string types, int errors)
    {
        var issues = new DataSourceWidget { Store = "$store:Docs", FileTypes = types }.Validate().ToList();

        Assert.Equal(errors, issues.Count);
        Assert.All(issues, issue => Assert.Equal("fileTypes", issue.Path));
    }

    [Fact]
    public void Knowledge_Covers_FolderAndTypes()
    {
        var knowledge = new Knowledge("Docs", "2026", [".pdf"]);

        Assert.True(knowledge.Covers("2026/a.pdf"));
        Assert.True(knowledge.Covers("2026/sub/a.PDF"));
        Assert.False(knowledge.Covers("2026/a.md"));
        Assert.False(knowledge.Covers("20267/a.pdf"));
        Assert.Equal("$store:Docs/2026 (.pdf)", knowledge.ToString());
    }

    private static WidgetTestHarness<DataSourceWidget> Harness(FakeDocumentStores stores, Action<DataSourceWidget> configure) =>
        new(configure, services => services.AddSingleton<IDocumentStores>(stores));

    // Records compare their lists by reference; compare the values.
    private sealed class KnowledgeComparer : IEqualityComparer<Knowledge?>
    {
        public static KnowledgeComparer Instance { get; } = new();

        public bool Equals(Knowledge? x, Knowledge? y) =>
            x is not null && y is not null && x.Store == y.Store && x.Folder == y.Folder && x.FileTypes.SequenceEqual(y.FileTypes);

        public int GetHashCode(Knowledge? obj) => obj?.Store.GetHashCode(StringComparison.Ordinal) ?? 0;
    }
}
