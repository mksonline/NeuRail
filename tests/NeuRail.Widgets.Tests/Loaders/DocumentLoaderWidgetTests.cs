using NeuRail.Core.Data;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.TestKit;
using NeuRail.Widgets.Loaders;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Tests.Loaders;

public sealed class DocumentLoaderWidgetTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Execute_MarkdownFile_EmitsItAsOneDocument()
    {
        var harness = new WidgetTestHarness<DocumentLoaderWidget>();
        harness.Widget.File = harness.Files.Add("notes.md", "# Notes\r\nHello");

        await harness.RunAsync(Token);

        Assert.Equal(new Document("notes.md", "# Notes\nHello"), Assert.Single(harness.Output(w => w.Documents)!));
    }

    [Fact]
    public async Task Execute_UnsupportedFileType_FailsListingTheSupportedTypes()
    {
        var harness = new WidgetTestHarness<DocumentLoaderWidget>(w => w.File = new FileRef("file-1", "report.pdf"));

        var exception = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Equal("NeuRail can't read \"report.pdf\".", exception.Message);
        Assert.Equal("Upload a file of one of these types instead: .md, .txt.", exception.Recommendation);
    }

    [Fact]
    public async Task Execute_FileNoLongerInTheProject_FailsWithAWayToFixIt()
    {
        var harness = new WidgetTestHarness<DocumentLoaderWidget>(w => w.File = new FileRef("gone", "old.md"));

        var exception = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Equal("The file \"old.md\" isn't in this project anymore.", exception.Message);
        Assert.Equal("Upload it again, then pick it in the Document Loader.", exception.Recommendation);
    }

    [Fact]
    public async Task Execute_NoFileNorStore_AsksForOne()
    {
        var exception = await Assert.ThrowsAsync<WidgetException>(() => new WidgetTestHarness<DocumentLoaderWidget>().RunAsync(Token));

        Assert.Equal("Choose an uploaded file, or a store.", exception.Message);
    }

    [Fact]
    public async Task Execute_Cancelled_Throws()
    {
        var harness = new WidgetTestHarness<DocumentLoaderWidget>();
        harness.Widget.File = harness.Files.Add("notes.md", "# Notes");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => harness.RunAsync(new CancellationToken(canceled: true)));
    }

    [Fact]
    public void Widget_WithFile_RoundTripsThroughJson() =>
        WidgetAssert.RoundTrips<DocumentLoaderWidget>(w => w.File = new FileRef("sample-md", "sample.md"));

    [Fact]
    public void Descriptor_Always_DescribesADocumentsSource()
    {
        var descriptor = WidgetDescriptor.Create<DocumentLoaderWidget>();

        Assert.Equal(("flowchemy.document-loader", "Document Loader", "Loaders", "Description"), (descriptor.TypeId, descriptor.Name, descriptor.Category, descriptor.Icon));
        Assert.Empty(descriptor.Inputs);
        Assert.Equal(("documents", "documents"), (descriptor.Outputs[0].Id, descriptor.Outputs[0].DataType));
        Assert.Equal(
            [("file", Editors.File, false), ("store", Editors.Store, false), ("path", Editors.Path, false)],
            descriptor.Properties.Select(property => (property.Id, property.Editor, property.Required)));
        Assert.Equal(("ocr", true), (descriptor.Requirements.Single().Component, descriptor.Requirements.Single().Optional));
    }

    [Fact]
    public async Task Execute_StoreFile_ParsesIt()
    {
        var stores = new FakeDocumentStores { Files = { ["reports/q3.md"] = "# Q3" } };
        var harness = FromStore(stores, "reports/q3.md");

        await harness.RunAsync(Token);

        Assert.Equal(new Document("reports/q3.md", "# Q3"), Assert.Single(harness.Output(w => w.Documents)!));
    }

    [Fact]
    public async Task Execute_StoreFolder_LoadsEveryReadableFile()
    {
        var stores = new FakeDocumentStores { Files = { ["a.md"] = "A", ["b.txt"] = "B", ["c.exe"] = "C", ["sub/d.md"] = "D" } };
        var harness = FromStore(stores, null);

        await harness.RunAsync(Token);

        Assert.Equal(["a.md", "b.txt"], harness.Output(w => w.Documents)!.Select(document => document.Name));
    }

    [Fact]
    public async Task Execute_StorePathMissing_SaysToBrowse()
    {
        var harness = FromStore(new FakeDocumentStores { Files = { ["a.md"] = "A" } }, "nope.md");

        var exception = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Equal("The store \"Docs\" has no file or folder \"nope.md\" that it offers.", exception.Message);
    }

    [Fact]
    public async Task Execute_StoreFolderWithoutReadableFiles_SaysWhichTypes()
    {
        var harness = FromStore(new FakeDocumentStores { Files = { ["c.exe"] = "C" } }, string.Empty);

        var exception = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Equal("The folder \"/\" of \"Docs\" has no file NeuRail can read.", exception.Message);
    }

    [Fact]
    public void Validate_FileAndStore_AsksForOne()
    {
        var issues = WidgetValidator.Validate(new DocumentLoaderWidget { File = new FileRef("f", "a.md"), Store = "$store:Docs" });

        Assert.Equal(["file", "store"], issues.Select(issue => issue.Path));
        Assert.All(issues, issue => Assert.Equal("Choose an uploaded file or a store, not both.", issue.Message));
    }

    private static WidgetTestHarness<DocumentLoaderWidget> FromStore(FakeDocumentStores stores, string? path) =>
        new(w =>
        {
            w.Store = "$store:Docs";
            w.Path = path;
        }, services => services.AddSingleton<IDocumentStores>(stores));
}
