using NeuRail.Core.Descriptors;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.TestKit;
using NeuRail.Widgets.Stores;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Tests.Stores;

/// <summary>Save to Store adds its text as a new file, never overwriting one (R1.40).</summary>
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

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void Descriptor_Always_DescribesAStoreSink()
    {
        var descriptor = WidgetDescriptor.Create(typeof(SaveToStoreWidget));

        Assert.Equal(("flowchemy.save-to-store", "Outputs"), (descriptor.TypeId, descriptor.Category));
        Assert.Equal(["text"], descriptor.Inputs.Select(port => port.Id));
        Assert.Equal(["savedPath"], descriptor.Outputs.Select(port => port.Id));
        Assert.Equal(
            [("store", Editors.Store, true), ("path", Editors.Path, true), ("ifExists", Editors.Select, false)],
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

    private WidgetTestHarness<SaveToStoreWidget> Harness(string path, ExistingFile ifExists = ExistingFile.AddNumber) =>
        new(w =>
        {
            w.Store = "$store:Reports";
            w.Path = path;
            w.IfExists = ifExists;
        }, services => services.AddSingleton<IDocumentStores>(_stores));
}
