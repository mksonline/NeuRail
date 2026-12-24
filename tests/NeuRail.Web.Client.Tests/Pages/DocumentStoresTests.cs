using Bunit;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Components;
using NeuRail.Web.Client.Tests.TestDoubles;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using StoresPage = NeuRail.Web.Client.Pages.DocumentStores;

namespace NeuRail.Web.Client.Tests.Pages;

/// <summary>
/// The Document Stores page (R1.40, Q20): laid out like Projects; the store dialog for the three kinds, a root and a
/// folder, subfolders, adding and file types; Browse with Test; Connect for OneDrive; and the delete confirmation.
/// </summary>
public sealed class DocumentStoresTests : ClientTestContext
{
    [Fact]
    public void Render_NoStores_InvitesToAddOne()
    {
        var cut = RenderStores();

        Assert.Equal("No document stores yet. Press Add New to add one.", cut.Find("#empty").TextContent);
        Assert.Equal("Search document stores", cut.Find("#search").GetAttribute("aria-label"));
    }

    [Fact]
    public void Render_LocalStore_ShowsKindAccessLocationAndReference()
    {
        var store = Api.AddDocumentStore("Docs", folder: "Contracts");

        var cut = RenderStores();

        var tile = Assert.Single(cut.FindAll("#tiles .tile"));
        Assert.Equal("Docs", tile.QuerySelector(".tile-link")?.TextContent);
        Assert.Equal(["Local folder", "Read only"], tile.QuerySelectorAll(".chip").Select(chip => chip.TextContent));
        Assert.Equal("Documents › Contracts", tile.QuerySelector(".location .path")?.TextContent);
        Assert.Equal("$store:Docs", tile.QuerySelector(".reference")?.TextContent);
        Assert.Contains($"accent-{StoresPage.AccentOf(store)}", tile.ClassList);
        Assert.Equal("Browse Docs", tile.QuerySelector($"#browse-{store.Id}")?.GetAttribute("aria-label"));
        Assert.Empty(tile.QuerySelectorAll($"#connect-{store.Id}"));
    }

    [Fact]
    public void Render_OneDriveNotConnected_OffersConnect()
    {
        var store = Api.AddDocumentStore("Cloud", DocumentStoreKind.OneDrive);
        var cut = RenderStores();

        var tile = Assert.Single(cut.FindAll("#tiles .tile"));
        Assert.Contains("Not connected", tile.TextContent, StringComparison.Ordinal);
        Assert.Equal("OneDrive › whole drive", tile.QuerySelector(".location .path")?.TextContent);
        cut.On($"#connect-{store.Id}", each => each.Click());

        Assert.EndsWith($"api/v1/document-stores/{store.Id}/connect", Navigation.Uri, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(DocumentStoreKind.Local, 3, "Local folder")]
    [InlineData(DocumentStoreKind.Network, 5, "Network share")]
    [InlineData(DocumentStoreKind.OneDrive, 0, "OneDrive")]
    public void Kinds_HaveTheirColourWordsAndIcon(DocumentStoreKind kind, int accent, string label)
    {
        var store = Api.AddDocumentStore("S", kind);

        Assert.Equal((accent, label), (StoresPage.AccentOf(store), StoresPage.KindLabel(kind)));
        Assert.False(string.IsNullOrEmpty(StoresPage.KindIcon(kind)));
    }

    [Fact]
    public void Location_OneDriveWithAccountAndFolder_NamesBoth()
    {
        var store = Api.AddDocumentStore("Cloud", DocumentStoreKind.OneDrive, "Work") with { Account = "Ada", Connected = true };

        Assert.Equal("OneDrive (Ada) › Work", StoresPage.Location(store));
        Assert.Equal("Documents › whole root", StoresPage.Location(Api.AddDocumentStore("Docs")));
    }

    [Fact]
    public void Render_ListPreference_ShowsARowPerStore()
    {
        Preferences.Initialize(PreferencesDto.Default with { ProjectView = ListView.List });
        Api.AddDocumentStore("Docs");
        Api.AddDocumentStore("Share", DocumentStoreKind.Network, "Team");

        var cut = RenderStores();

        var rows = cut.FindAll("#list tbody tr");
        Assert.Equal(2, rows.Count);
        Assert.Contains("Team share › Team", rows[1].TextContent, StringComparison.Ordinal);
        Assert.Contains("Read only", rows[1].TextContent, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("connected", "OneDrive is connected.")]
    [InlineData("cancelled", "The OneDrive sign-in was cancelled.")]
    [InlineData("expired", "That OneDrive sign-in had expired")]
    [InlineData("failed", "OneDrive couldn't be connected.")]
    public void Render_OneDriveOutcome_SaysHowTheSignInEnded(string outcome, string message)
    {
        Render<MudSnackbarProvider>();
        var snackbars = Services.GetRequiredService<ISnackbar>();
        Navigation.NavigateTo($"document-stores?onedrive={outcome}");

        RenderStores();

        Assert.Contains(snackbars.ShownSnackbars, snackbar => snackbar.Message?.Contains(message, StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task Search_Text_AsksTheServerFromPageOne()
    {
        Api.AddDocumentStore("Docs");
        Api.AddDocumentStore("Contracts", folder: "Legal");
        var cut = RenderStores();

        await cut.InvokeAsync(() => cut.FindComponents<MudTextField<string>>()[0].Instance.ValueChanged.InvokeAsync("legal"));

        Assert.Equal("GetDocumentStores legal|1|6", Api.Calls[^1]);
        Assert.Contains("Contracts", Assert.Single(cut.FindAll(".store")).TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Pages_SevenStores_ShowsSixThenOne()
    {
        for (var i = 1; i <= 7; i++)
        {
            Api.AddDocumentStore($"Store{i}");
        }

        var cut = RenderStores();

        Assert.Equal(6, cut.FindAll(".store").Count);
        await cut.InvokeAsync(() => cut.FindComponent<MudPagination>().Instance.SelectedChanged.InvokeAsync(2));
        Assert.Equal("Items 7 to 7 of 7", cut.Find("#range").TextContent);
    }

    [Fact]
    public void Add_LocalStore_SendsItsSettings()
    {
        var dialogs = RenderHosts();
        var cut = Render<StoresPage>();
        cut.On("#add", each => each.Click());

        dialogs.WaitForAssertion(() => Assert.NotNull(dialogs.Find("#store-name")));
        dialogs.On("#store-name", each => each.Input(" Docs "));
        dialogs.On("#store-folder", each => each.Input("/Contracts/"));
        dialogs.On("#store-file-types", each => each.Input(".md, .csv"));
        Assert.Contains("Used in a widget's store field as $store:Docs.", dialogs.Markup, StringComparison.Ordinal);
        dialogs.On("#store-save", each => each.Click());

        cut.WaitForAssertion(() => Assert.Contains("CreateDocumentStore Docs||Local|Documents|/Contracts/|False|False|.md,.csv", Api.Calls));
        cut.WaitForAssertion(() => Assert.Single(cut.FindAll(".store")));
    }

    [Fact]
    public async Task Add_SwitchesAndOneDrive_SendNoRoot()
    {
        var dialogs = RenderHosts();
        Render<StoresPage>().On("#add", each => each.Click());
        dialogs.WaitForAssertion(() => Assert.NotNull(dialogs.Find("#store-name")));

        dialogs.On("#store-name", each => each.Input("Cloud"));
        await dialogs.InvokeAsync(() => dialogs.FindComponent<MudRadioGroup<DocumentStoreKind>>().Instance.ValueChanged.InvokeAsync(DocumentStoreKind.OneDrive));
        foreach (var toggle in dialogs.FindComponents<MudSwitch<bool>>())
        {
            await dialogs.InvokeAsync(() => toggle.Instance.ValueChanged.InvokeAsync(true));
        }

        Assert.Empty(dialogs.FindAll("#store-root"));
        Assert.Contains("press Connect", dialogs.Find("#store-kind-help").TextContent, StringComparison.Ordinal);
        dialogs.On("#store-save", each => each.Click());

        dialogs.WaitForAssertion(() => Assert.Contains("CreateDocumentStore Cloud||OneDrive|||True|True|", Api.Calls));
    }

    [Fact]
    public async Task Add_Network_ChoosesANetworkRoot()
    {
        var dialogs = RenderHosts();
        Render<StoresPage>().On("#add", each => each.Click());
        dialogs.WaitForAssertion(() => Assert.NotNull(dialogs.Find("#store-name")));

        dialogs.On("#store-name", each => each.Input("Share"));
        await dialogs.InvokeAsync(() => dialogs.FindComponent<MudRadioGroup<DocumentStoreKind>>().Instance.ValueChanged.InvokeAsync(DocumentStoreKind.Network));
        dialogs.On("#store-save", each => each.Click());

        dialogs.WaitForAssertion(() => Assert.Contains(Api.Calls, call => call.StartsWith("CreateDocumentStore Share||Network|Team share|", StringComparison.Ordinal)));
    }

    [Fact]
    public void Add_NoOneDriveAndNoNetwork_DisablesThoseKinds()
    {
        Api.DocumentStoreSetup = new([new StoreRootDto("Documents", false)], false, 1, [".md"]);
        var dialogs = RenderHosts();
        Render<StoresPage>().On("#add", each => each.Click());

        dialogs.WaitForAssertion(() => Assert.NotNull(dialogs.Find("#store-name")));
        Assert.False(Radio(dialogs, "store-local").HasAttribute("disabled"));
        Assert.True(Radio(dialogs, "store-network").HasAttribute("disabled"));
        Assert.True(Radio(dialogs, "store-onedrive").HasAttribute("disabled"));
    }

    [Fact]
    public void Add_InvalidNameOrNameInUse_ShowsWhy()
    {
        Api.AddDocumentStore("Docs");
        var dialogs = RenderHosts();
        Render<StoresPage>().On("#add", each => each.Click());
        dialogs.WaitForAssertion(() => Assert.NotNull(dialogs.Find("#store-name")));

        dialogs.On("#store-name", each => each.Input("1st"));
        Assert.Contains("Start with a letter or _", dialogs.Markup, StringComparison.Ordinal);
        Assert.True(dialogs.Find("#store-save").HasAttribute("disabled"));
        dialogs.On("#store-name", each => each.Input("docs"));
        dialogs.On("#store-save", each => each.Click());

        dialogs.WaitForAssertion(() => Assert.Contains("A document store named \"docs\" already exists.", dialogs.Markup, StringComparison.Ordinal));
    }

    [Fact]
    public void Add_Cancelled_CreatesNothing()
    {
        var dialogs = RenderHosts();
        Render<StoresPage>().On("#add", each => each.Click());
        dialogs.WaitForAssertion(() => Assert.NotNull(dialogs.Find("#store-name")));

        dialogs.On("#store-cancel", each => each.Click());

        dialogs.WaitForAssertion(() => Assert.Empty(dialogs.FindAll("#store-name")));
        Assert.DoesNotContain(Api.Calls, call => call.StartsWith("CreateDocumentStore", StringComparison.Ordinal));
    }

    [Fact]
    public void Edit_Renamed_WarnsAndKeepsTheKind()
    {
        var store = Api.AddDocumentStore("Docs", folder: "Contracts");
        var dialogs = RenderHosts();
        var cut = Render<StoresPage>();
        cut.On($"#edit-{store.Id}", each => each.Click());
        dialogs.WaitForAssertion(() => Assert.Equal("Docs", dialogs.Find("#store-name").GetAttribute("value")));

        Assert.Equal("Contracts", dialogs.Find("#store-folder").GetAttribute("value"));
        Assert.Contains("can't change", dialogs.Find("#store-kind-help").TextContent, StringComparison.Ordinal);
        dialogs.On("#store-name", each => each.Input("Papers"));
        Assert.Contains("$store:Docs keep that name", dialogs.Find("#store-renamed").TextContent, StringComparison.Ordinal);
        dialogs.On("#store-save", each => each.Click());

        cut.WaitForAssertion(() => Assert.Contains($"UpdateDocumentStore {store.Id}|Papers||Local|Documents|Contracts|False|False|.md,.txt", Api.Calls));
    }

    [Fact]
    public async Task Edit_OneDriveStartsAdding_SaysToConnectAgain()
    {
        var store = Api.AddDocumentStore("Cloud", DocumentStoreKind.OneDrive);
        Api.DocumentStores[0] = store with { Connected = true };
        var dialogs = RenderHosts();
        Render<StoresPage>().On($"#edit-{store.Id}", each => each.Click());
        dialogs.WaitForAssertion(() => Assert.NotNull(dialogs.Find("#store-name")));

        await dialogs.InvokeAsync(() => dialogs.FindComponents<MudSwitch<bool>>()[1].Instance.ValueChanged.InvokeAsync(true));

        Assert.NotNull(dialogs.Find("#store-reconnect"));
    }

    [Fact]
    public void Browse_ListsFilesOpensFoldersAndTests()
    {
        var store = Api.AddDocumentStore("Docs");
        Api.StoreFolders[(store.Id, string.Empty)] = [new("Contracts", "Contracts", true, null, null), new("top.md", "top.md", false, 1536, null)];
        Api.StoreFolders[(store.Id, "Contracts")] = [new("offer.md", "Contracts/offer.md", false, 12, null)];
        Api.StoreTest = new StoreTestDto(false, "The folder doesn't exist.");
        var dialogs = RenderHosts();
        Render<StoresPage>().On($"#browse-{store.Id}", each => each.Click());

        dialogs.WaitForAssertion(() => Assert.Equal(2, dialogs.FindAll(".entry").Count));
        Assert.Contains("1.5 KB", dialogs.Markup, StringComparison.Ordinal);
        dialogs.On(".entry.folder", each => each.Click());
        dialogs.WaitForAssertion(() => Assert.Contains("offer.md", dialogs.Markup, StringComparison.Ordinal));
        Assert.Equal("Documents › Contracts", dialogs.Find("#browse-location").TextContent.Trim());
        dialogs.On("#browse-up", each => each.Click());
        dialogs.WaitForAssertion(() => Assert.Empty(dialogs.FindAll("#browse-up")));
        dialogs.On("#browse-test", each => each.Click());

        dialogs.WaitForAssertion(() => Assert.Equal("The folder doesn't exist.", dialogs.Find("#browse-test-result").TextContent.Trim()));
        Assert.Contains($"BrowseDocumentStore {store.Id}|Contracts", Api.Calls);
        dialogs.On("#browse-close", each => each.Click());
        dialogs.WaitForAssertion(() => Assert.Empty(dialogs.FindAll("#browse-test")));
    }

    [Fact]
    public void Browse_EmptyFolder_SaysWhatItOffers()
    {
        var store = Api.AddDocumentStore("Docs");
        var dialogs = RenderHosts();
        Render<StoresPage>().On($"#browse-{store.Id}", each => each.Click());

        dialogs.WaitForAssertion(() => Assert.Equal("No .md, .txt files here.", dialogs.Find("#browse-empty").TextContent));
    }

    [Fact]
    public void Browse_Fails_ShowsTheProblem()
    {
        var store = Api.AddDocumentStore("Cloud", DocumentStoreKind.OneDrive);
        Api.FailWith(nameof(INeuRailApi.BrowseDocumentStoreAsync), new ApiException("Connect this store to OneDrive first.", 409));
        var dialogs = RenderHosts();
        Render<StoresPage>().On($"#browse-{store.Id}", each => each.Click());

        dialogs.WaitForAssertion(() => Assert.Equal("Connect this store to OneDrive first.", dialogs.Find("#browse-error").TextContent.Trim()));
    }

    [Fact]
    public void Delete_UsedByProjects_NamesThemAndDeletesOnConfirm()
    {
        var store = Api.AddDocumentStore("Docs");
        Api.DocumentStoreUsage[store.Id] = ["Hello World"];
        var dialogs = RenderHosts();
        var cut = Render<StoresPage>();
        cut.On($"#delete-{store.Id}", each => each.Click());

        Assert.Contains("Delete document store", dialogs.Markup, StringComparison.Ordinal);
        Assert.Contains("These projects still use $store:Docs, which will stop working: Hello World. What people said about its files under Ontology is deleted too.", dialogs.Markup, StringComparison.Ordinal);
        ClickButton(dialogs, "Delete");

        cut.WaitForAssertion(() => Assert.Equal("No document stores yet. Press Add New to add one.", cut.Find("#empty").TextContent));
    }

    [Fact]
    public void Render_Prerendering_ShowsLoadingAndCallsNothing()
    {
        SetRendererInfo(new RendererInfo("Static", isInteractive: false));

        var cut = RenderStores();

        Assert.NotNull(cut.Find("#loading"));
        Assert.Empty(Api.Calls);
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData(500L, "500 B")]
    [InlineData(3L * 1024 * 1024, "3 MB")]
    public void SizeText_WritesBytesInWords(long? bytes, string expected)
    {
        Assert.Equal(expected, StoreBrowseDialog.SizeText(bytes));
    }

    [Fact]
    public async Task Helpers_NullArguments_Throw()
    {
        Assert.Throws<ArgumentNullException>(() => StoresPage.Reference(null!));
        Assert.Throws<ArgumentNullException>(() => StoresPage.Location(null!));
        Assert.Throws<ArgumentNullException>(() => StoresPage.AccentOf(null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => DocumentStoreDialog.ShowAsync(null!, "t", "s"));
        await Assert.ThrowsAsync<ArgumentNullException>(() => StoreBrowseDialog.ShowAsync(null!, Api.AddDocumentStore("X")));
        Assert.Equal([".md", ".csv"], DocumentStoreDialog.SplitFileTypes(" .md ; .csv,"));
    }

    // MudRadio puts the id on its input or on the label around it, depending on the version.
    private static AngleSharp.Dom.IElement Radio(IRenderedComponent<MudDialogProvider> dialogs, string id) => dialogs.Find($"input#{id}, #{id} input");

    private IRenderedComponent<StoresPage> RenderStores()
    {
        Render<MudPopoverProvider>();
        return Render<StoresPage>();
    }
}
