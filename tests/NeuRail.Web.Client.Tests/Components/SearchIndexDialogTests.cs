using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Components;
using NeuRail.Web.Client.Tests.TestDoubles;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

namespace NeuRail.Web.Client.Tests.Components;

/// <summary>A store's search index dialog (R2.1): choose the connection and model, build or refresh, see problems, remove.</summary>
public sealed class SearchIndexDialogTests : ClientTestContext
{
    private readonly DocumentStoreDto _store;

    public SearchIndexDialogTests()
    {
        _store = Api.AddDocumentStore("Contracts");
        Api.Credentials.Add(new CredentialDto(Api.NextId(), "Hosted", "openai-compatible", new Dictionary<string, string>(), HasSecret: true, IsLocal: false, FakeNeuRailApi.Now));
        Api.Credentials.Add(new CredentialDto(Api.NextId(), "Local", "ollama", new Dictionary<string, string>(), HasSecret: false, IsLocal: true, FakeNeuRailApi.Now));
    }

    [Fact]
    public void Open_NoIndex_SaysSoAndPicksALocalConnection()
    {
        var dialogs = Open();

        Assert.Equal("This store has no search index yet.", dialogs.Find("#index-status").TextContent);
        Assert.Contains("Local", dialogs.Find("#index-credential").GetAttribute("value") ?? dialogs.Find(".mud-select").TextContent, StringComparison.Ordinal);
        Assert.Empty(dialogs.FindAll("#index-remove"));
        Assert.True(dialogs.Find("#index-build").HasAttribute("disabled"));
    }

    [Fact]
    public void Open_LocalDatabaseCredential_IsNotOffered()
    {
        Api.Credentials.Insert(0, new CredentialDto(Api.NextId(), "Ledger", CredentialDto.DatabaseKind, new Dictionary<string, string>(), HasSecret: false, IsLocal: true, FakeNeuRailApi.Now));

        var dialogs = Open();

        var picked = dialogs.Find("#index-credential").GetAttribute("value") ?? dialogs.Find(".mud-select").TextContent;
        Assert.Contains("Local", picked, StringComparison.Ordinal);
        Assert.DoesNotContain("Ledger", dialogs.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_NewModel_SavesItThenBuildsAndReports()
    {
        Api.BuildProblems = [new IndexFileProblemDto("scan.pdf", "It has no text.")];
        var dialogs = Open();

        dialogs.On("#index-model", each => each.Change("nomic-embed-text"));
        dialogs.On("#index-build", each => each.Click());

        dialogs.WaitForAssertion(() => Assert.Contains("3 of 4 files indexed", dialogs.Find("#index-result").TextContent, StringComparison.Ordinal));
        Assert.Equal(
            [$"SetSearchIndex {_store.Id} Local nomic-embed-text", $"BuildSearchIndex {_store.Id}"],
            Api.Calls.Where(call => call.StartsWith("SetSearchIndex", StringComparison.Ordinal) || call.StartsWith("BuildSearchIndex", StringComparison.Ordinal)));
        Assert.Contains("scan.pdf: It has no text.", dialogs.Find("#index-problems").TextContent, StringComparison.Ordinal);
        Assert.StartsWith("3 files, 12 passages.", dialogs.Find("#index-status").TextContent, StringComparison.Ordinal);
        Assert.Equal("Refresh", dialogs.Find("#index-build").TextContent.Trim());
    }

    [Fact]
    public void Refresh_SameModel_BuildsWithoutSaving()
    {
        Api.SearchIndex = new SearchIndexDto("Local", "nomic-embed-text", FakeNeuRailApi.Now, 3, 12);
        var dialogs = Open();

        dialogs.On("#index-build", each => each.Click());

        dialogs.WaitForAssertion(() => Assert.NotNull(dialogs.Find("#index-result")));
        Assert.DoesNotContain(Api.Calls, call => call.StartsWith("SetSearchIndex", StringComparison.Ordinal));
    }

    [Fact]
    public void Remove_ClearsTheIndex()
    {
        Api.SearchIndex = new SearchIndexDto("Local", "nomic-embed-text", FakeNeuRailApi.Now, 3, 12);
        var dialogs = Open();

        dialogs.On("#index-remove", each => each.Click());

        dialogs.WaitForAssertion(() => Assert.Equal("This store has no search index yet.", dialogs.Find("#index-status").TextContent));
        Assert.Contains($"RemoveSearchIndex {_store.Id}", Api.Calls);
    }

    [Fact]
    public async Task ShowAsync_NullArguments_Throw()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() => SearchIndexDialog.ShowAsync(null!, _store));
        await Assert.ThrowsAsync<ArgumentNullException>(() => SearchIndexDialog.ShowAsync(Services.GetRequiredService<IDialogService>(), null!));
    }

    private IRenderedComponent<MudDialogProvider> Open()
    {
        var dialogs = RenderHosts();
        var service = Services.GetRequiredService<IDialogService>();
        _ = dialogs.InvokeAsync(() => SearchIndexDialog.ShowAsync(service, _store));
        dialogs.WaitForAssertion(() => Assert.NotEmpty(dialogs.Find("#index-status").TextContent));
        return dialogs;
    }
}
