using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flowchemy.Core.References;
using Flowchemy.Infrastructure.Audit;
using Flowchemy.Infrastructure.Data;
using Flowchemy.Web.Api;
using Flowchemy.Web.Client.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DocumentStoreKind = Flowchemy.Web.Client.Api.DocumentStoreKind;

namespace Flowchemy.Web.Tests.Api;

/// <summary>
/// The document store endpoints (R1.40, owner decision Q20): stores inside the administrator's roots, by name and
/// folder only; Browse and Test by the store's rules; the OneDrive connection's start and callback; usage.
/// </summary>
public sealed class DocumentStoreApiTests : IAsyncLifetime
{
    private readonly FlowchemyAppFactory _factory = new() { OneDriveConfigured = true };
    private HttpClient _client = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _client = await _factory.SignedInClientAsync("ada@flowchemy.test");
        Write("top.md", "top");
        Write("image.png", "png");
        Write("Contracts/offer.md", "offer");
    }

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task Setup_NamesTheRootsButNeverTheirPaths()
    {
        var body = await _client.GetStringAsync("api/v1/document-stores/setup", Ct);

        var setup = JsonSerializer.Deserialize<DocumentStoreSetupDto>(body, JsonSerializerOptions.Web)!;
        Assert.Equal([new StoreRootDto("Documents", false)], setup.Roots);
        Assert.True(setup.OneDrive);
        Assert.Equal([".md", ".txt", ".pdf", ".docx", ".pptx", ".xlsx", ".csv", ".tsv"], setup.DefaultFileTypes);
        Assert.DoesNotContain(Path.GetTempPath().TrimEnd('\\', '/').Replace("\\", "\\\\", StringComparison.Ordinal), body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Create_Local_Returns201WithItsFolderNormalized()
    {
        var response = await _client.PostAsJsonAsync("api/v1/document-stores", Input("Docs", folder: "/Contracts/", fileTypes: [".MD", "csv"]), Ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var store = (await response.Content.ReadFromJsonAsync<DocumentStoreDto>(Ct))!;
        Assert.Equal(("Docs", DocumentStoreKind.Local, "Documents", "Contracts", (bool?)null), (store.Name, store.Kind, store.Root, store.Folder, store.Connected));
        Assert.Equal([".md", ".csv"], store.FileTypes);
        Assert.Equal($"/api/v1/document-stores/{store.Id}", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Create_WithoutFileTypes_OffersEveryParsedType()
    {
        var store = await CreateAsync(Input("Docs"));

        Assert.Equal([".md", ".txt", ".pdf", ".docx", ".pptx", ".xlsx", ".csv", ".tsv"], store.FileTypes);
        Assert.False(store.IncludeSubfolders || store.CanAdd);
    }

    [Theory]
    [InlineData("1st", null, null, "name")]
    [InlineData("Docs", "Elsewhere", null, "root")]
    [InlineData("Docs", null, "../secret", "folder")]
    [InlineData("Docs", null, "a\\b", "folder")]
    [InlineData("Docs", null, ".git", "folder")]
    [InlineData("Docs", null, "C:", "folder")]
    public async Task Create_BadInput_Is400OnItsField(string name, string? root, string? folder, string field)
    {
        var response = await _client.PostAsJsonAsync("api/v1/document-stores", Input(name, root: root ?? "Documents", folder: folder), Ct);

        await ProjectApiTests.AssertProblemAsync(response, field);
    }

    [Fact]
    public async Task Create_NetworkKindOnALocalRoot_Is400()
    {
        var response = await _client.PostAsJsonAsync("api/v1/document-stores", Input("Share", kind: DocumentStoreKind.Network), Ct);

        await ProjectApiTests.AssertProblemAsync(response, "root");
    }

    [Fact]
    public async Task Create_BadFileTypesOrDescription_Is400()
    {
        var response = await _client.PostAsJsonAsync("api/v1/document-stores", Input("Docs", fileTypes: ["../exe"]) with { Description = "two\nlines" }, Ct);

        var errors = await ProjectApiTests.AssertProblemAsync(response, "fileTypes");
        Assert.True(errors.TryGetProperty("description", out _));
    }

    [Fact]
    public async Task Create_NameInUseInAnyCase_Is400()
    {
        await CreateAsync(Input("Docs"));

        var response = await _client.PostAsJsonAsync("api/v1/document-stores", Input("DOCS"), Ct);

        await ProjectApiTests.AssertProblemAsync(response, "name");
    }

    [Fact]
    public async Task Create_OneDriveWithARoot_Is400()
    {
        var response = await _client.PostAsJsonAsync("api/v1/document-stores", Input("Cloud", kind: DocumentStoreKind.OneDrive, root: "Documents"), Ct);

        await ProjectApiTests.AssertProblemAsync(response, "root");
    }

    [Fact]
    public async Task Create_OneDrive_IsNotConnectedYet()
    {
        var store = await CreateAsync(Input("Cloud", kind: DocumentStoreKind.OneDrive, root: null, folder: "Contracts"));

        Assert.Equal((false, (string?)null, (string?)null), (store.Connected, store.Root, store.Account));
    }

    [Fact]
    public async Task Update_ChangesTheSettingsButNotTheKind()
    {
        var store = await CreateAsync(Input("Docs"));

        var changed = await _client.PutAsJsonAsync($"api/v1/document-stores/{store.Id}", Input("Papers", folder: "Contracts", subfolders: true, canAdd: true), Ct);
        var kind = await _client.PutAsJsonAsync($"api/v1/document-stores/{store.Id}", Input("Papers", kind: DocumentStoreKind.OneDrive, root: null), Ct);

        var updated = (await changed.Content.ReadFromJsonAsync<DocumentStoreDto>(Ct))!;
        Assert.Equal(("Papers", "Contracts", true, true), (updated.Name, updated.Folder, updated.IncludeSubfolders, updated.CanAdd));
        await ProjectApiTests.AssertProblemAsync(kind, "kind");
    }

    [Fact]
    public async Task Update_Missing_Is404()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await _client.PutAsJsonAsync($"api/v1/document-stores/{Guid.NewGuid()}", Input("Docs"), Ct)).StatusCode);
    }

    [Fact]
    public async Task Get_And_List_FindTheStoreByNameDescriptionOrLocation()
    {
        var store = await CreateAsync(Input("Docs", folder: "Contracts") with { Description = "Signed papers" });
        await CreateAsync(Input("Other"));

        var got = (await _client.GetFromJsonAsync<DocumentStoreDto>($"api/v1/document-stores/{store.Id}", Ct))!;
        Assert.Equal((store.Id, store.Name, store.Description, store.Folder), (got.Id, got.Name, got.Description, got.Folder));
        Assert.Equal(store.FileTypes, got.FileTypes);
        foreach (var search in new[] { "docs", "SIGNED", "contracts" })
        {
            var page = await _client.GetFromJsonAsync<DocumentStorePageDto>($"api/v1/document-stores?search={search}", Ct);
            Assert.Equal("Docs", Assert.Single(page!.Items).Name);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"api/v1/document-stores/{Guid.NewGuid()}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.GetAsync("api/v1/document-stores?pageSize=0", Ct)).StatusCode);
    }

    [Fact]
    public async Task Delete_RemovesItLeavesTheFilesAndAudits()
    {
        var store = await CreateAsync(Input("Docs"));

        var response = await _client.DeleteAsync($"api/v1/document-stores/{store.Id}", Ct);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.True(File.Exists(Path.Join(_factory.DocumentsDirectory, "top.md")));
        await using var scope = _factory.Services.CreateAsyncScope();
        var types = await scope.ServiceProvider.GetRequiredService<FlowchemyDbContext>().AuditEvents
            .Where(entry => entry.Type.StartsWith("document-store.")).OrderBy(entry => entry.Id).Select(entry => entry.Type).ToListAsync(Ct);
        Assert.Equal([AuditEventTypes.DocumentStoreCreated, AuditEventTypes.DocumentStoreDeleted], types);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.DeleteAsync($"api/v1/document-stores/{store.Id}", Ct)).StatusCode);
    }

    [Fact]
    public async Task Browse_StoreFolder_ListsItsFilesOfItsTypes()
    {
        var store = await CreateAsync(Input("Docs"));

        var body = await _client.GetStringAsync($"api/v1/document-stores/{store.Id}/browse", Ct);

        var listing = JsonSerializer.Deserialize<StoreBrowseDto>(body, JsonSerializerOptions.Web)!;
        Assert.Equal(string.Empty, listing.Path);
        Assert.Equal(["top.md"], listing.Entries.Select(entry => entry.Name));
        Assert.DoesNotContain("flowchemy-web-tests", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Browse_SubfoldersWhenIncluded_OpenAFolder()
    {
        var store = await CreateAsync(Input("Docs", subfolders: true));

        var top = await _client.GetFromJsonAsync<StoreBrowseDto>($"api/v1/document-stores/{store.Id}/browse", Ct);
        var inside = await _client.GetFromJsonAsync<StoreBrowseDto>($"api/v1/document-stores/{store.Id}/browse?path=Contracts", Ct);

        Assert.Equal(["Contracts", "top.md"], top!.Entries.Select(entry => entry.Name));
        Assert.Equal(("Contracts", "Contracts/offer.md"), (inside!.Path, Assert.Single(inside.Entries).Path));
    }

    [Theory]
    [InlineData("Contracts", HttpStatusCode.BadRequest)]
    [InlineData("..", HttpStatusCode.BadRequest)]
    [InlineData("..%2F..", HttpStatusCode.BadRequest)]
    [InlineData("%2E%2E", HttpStatusCode.BadRequest)]
    public async Task Browse_RefusedPath_IsAProblemWithoutTheServerPath(string path, HttpStatusCode status)
    {
        var store = await CreateAsync(Input("Docs"));

        var response = await _client.GetAsync($"api/v1/document-stores/{store.Id}/browse?path={path}", Ct);

        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain("flowchemy-web-tests", await response.Content.ReadAsStringAsync(Ct), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Browse_MissingFolder_Is404Problem()
    {
        var store = await CreateAsync(Input("Docs", folder: "Nope"));

        var response = await _client.GetAsync($"api/v1/document-stores/{store.Id}/browse", Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("doesn't exist", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Browse_OneDriveNotConnected_Is409()
    {
        var store = await CreateAsync(Input("Cloud", kind: DocumentStoreKind.OneDrive, root: null));

        Assert.Equal(HttpStatusCode.Conflict, (await _client.GetAsync($"api/v1/document-stores/{store.Id}/browse", Ct)).StatusCode);
    }

    [Fact]
    public async Task Test_ReadableFolder_Succeeds()
    {
        var store = await CreateAsync(Input("Docs", canAdd: true));

        var response = await _client.PostAsync($"api/v1/document-stores/{store.Id}/test", null, Ct);

        var result = (await response.Content.ReadFromJsonAsync<StoreTestDto>(Ct))!;
        Assert.Equal((true, "The folder can be read, and files can be added."), (result.Success, result.Message));
        Assert.Equal(HttpStatusCode.NotFound, (await _client.PostAsync($"api/v1/document-stores/{Guid.NewGuid()}/test", null, Ct)).StatusCode);
    }

    [Fact]
    public async Task Connect_OneDrive_RedirectsToMicrosoftWithAStateAndPkce()
    {
        var store = await CreateAsync(Input("Cloud", kind: DocumentStoreKind.OneDrive, root: null));

        var response = await _client.GetAsync($"api/v1/document-stores/{store.Id}/connect", Ct);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!.AbsoluteUri;
        Assert.StartsWith("https://login.test/common/oauth2/v2.0/authorize?client_id=test-client&", location, StringComparison.Ordinal);
        var redirect = Uri.UnescapeDataString(location.Split('&').Single(part => part.StartsWith("redirect_uri=", StringComparison.Ordinal))["redirect_uri=".Length..]);
        Assert.StartsWith("https://", redirect, StringComparison.Ordinal);
        Assert.EndsWith("/oauth/onedrive", redirect, StringComparison.Ordinal);
        Assert.Contains("&state=", location, StringComparison.Ordinal);
        Assert.Contains("code_challenge_method=S256", location, StringComparison.Ordinal);
        Assert.DoesNotContain("test-client-secret", location, StringComparison.Ordinal);
        var cookie = response.Headers.GetValues("Set-Cookie").Single(value => value.StartsWith(DocumentStoreEndpoints.DriveBrowserCookie + "=", StringComparison.Ordinal));
        Assert.Contains("path=/", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Connect_LocalStore_Is400()
    {
        var store = await CreateAsync(Input("Docs"));

        Assert.Equal(HttpStatusCode.BadRequest, (await _client.GetAsync($"api/v1/document-stores/{store.Id}/connect", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"api/v1/document-stores/{Guid.NewGuid()}/connect", Ct)).StatusCode);
    }

    [Theory]
    [InlineData("?state=forged&code=c", "onedrive=expired")]
    [InlineData("", "onedrive=expired")]
    public async Task Callback_WithoutSession_AnswersAPageThatMovesOn(string query, string target)
    {
        var response = await _factory.CreateClient().GetAsync($"oauth/onedrive{query}", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains(target, await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
    }

    [Fact]
    public async Task Callback_UserCancelledInTheSameBrowser_SaysSo()
    {
        var (state, nonce) = await StartSignInAsync();
        using var request = new HttpRequestMessage(HttpMethod.Get, $"oauth/onedrive?state={state}&error=access_denied&error_description=%3Cscript%3E");
        request.Headers.Add("Cookie", $"{DocumentStoreEndpoints.DriveBrowserCookie}={nonce}");

        var response = await _factory.CreateClient().SendAsync(request, Ct);

        var page = await response.Content.ReadAsStringAsync(Ct);
        Assert.Contains("onedrive=cancelled", page, StringComparison.Ordinal);
        Assert.DoesNotContain("<script>", page, StringComparison.Ordinal);
        Assert.Contains(response.Headers.GetValues("Set-Cookie"), value => value.StartsWith(DocumentStoreEndpoints.DriveBrowserCookie + "=;", StringComparison.Ordinal));
    }

    // RFC 9700 4.7: someone who forwards their sign-in link can't get another person's drive onto their store.
    [Fact]
    public async Task Callback_InAnotherBrowser_IsRefused()
    {
        var (state, _) = await StartSignInAsync();

        var page = await _factory.CreateClient().GetStringAsync($"oauth/onedrive?state={state}&error=access_denied", Ct);

        Assert.Contains("onedrive=expired", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Usage_ProjectsReferringToTheStore_AreNamed()
    {
        var store = await CreateAsync(Input("Docs"));
        var uses = await FlowchemyAppFactory.CreateProjectAsync(_client, "Uses it");
        await FlowchemyAppFactory.CreateProjectAsync(_client, "Plain");
        await _factory.SetWorkflowDocumentAsync(uses, "{\"nodes\":[{\"properties\":{\"store\":\"$store:docs\",\"file\":\"top.md\"}}]}");

        var usage = await _client.GetFromJsonAsync<UsageDto>($"api/v1/document-stores/{store.Id}/usage", Ct);

        Assert.Equal(["Uses it"], usage!.Projects);
        Assert.True(ReferenceUsage.RefersTo("{\"s\":\"$store:Docs\"}", ReferenceSyntax.Store, "Docs"));
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"api/v1/document-stores/{Guid.NewGuid()}/usage", Ct)).StatusCode);
    }

    private async Task<(string State, string Nonce)> StartSignInAsync()
    {
        var store = await CreateAsync(Input("Cloud", kind: DocumentStoreKind.OneDrive, root: null));
        var response = await _client.GetAsync($"api/v1/document-stores/{store.Id}/connect", Ct);
        var state = response.Headers.Location!.Query.Split('&').Single(part => part.StartsWith("state=", StringComparison.Ordinal))["state=".Length..];
        var cookie = response.Headers.GetValues("Set-Cookie").Single(value => value.StartsWith(DocumentStoreEndpoints.DriveBrowserCookie + "=", StringComparison.Ordinal));
        return (state, cookie[(DocumentStoreEndpoints.DriveBrowserCookie.Length + 1)..cookie.IndexOf(';', StringComparison.Ordinal)]);
    }

    [Fact]
    public async Task Files_UploadedStore_UploadBrowseDeleteAndAudit()
    {
        var store = await CreateAsync(Input("Uploads", kind: DocumentStoreKind.Uploaded, root: null));

        var upload = await _client.PostAsync($"api/v1/document-stores/{store.Id}/files", FileApiTests.Upload("../brief.md", "hi"u8.ToArray()), Ct);
        var again = await _client.PostAsync($"api/v1/document-stores/{store.Id}/files", FileApiTests.Upload("brief.md", "hi"u8.ToArray()), Ct);
        var listed = await _client.GetFromJsonAsync<JsonElement>($"api/v1/document-stores/{store.Id}/browse", Ct);
        var deleted = await _client.DeleteAsync($"api/v1/document-stores/{store.Id}/files?path=brief.md", Ct);
        var missing = await _client.DeleteAsync($"api/v1/document-stores/{store.Id}/files?path=brief.md", Ct);

        Assert.Equal(HttpStatusCode.Created, upload.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Contains("brief.md", listed.ToString(), StringComparison.Ordinal);
        Assert.Equal((HttpStatusCode.NoContent, HttpStatusCode.NotFound), (deleted.StatusCode, missing.StatusCode));
        await using var scope = _factory.Services.CreateAsyncScope();
        var audit = await scope.ServiceProvider.GetRequiredService<FlowchemyDbContext>().AuditEvents
            .Where(entry => entry.Type == AuditEventTypes.DocumentStoreFileAdded || entry.Type == AuditEventTypes.DocumentStoreFileDeleted).ToListAsync(Ct);
        Assert.Equal(["Uploads: brief.md", "Uploads: brief.md"], audit.Select(entry => entry.Subject));
    }

    [Fact]
    public async Task Files_LocalStoreOrBadFile_AreRefused()
    {
        var local = await CreateAsync(Input("Docs", canAdd: true));
        var uploaded = await CreateAsync(Input("Uploads", kind: DocumentStoreKind.Uploaded, root: null));

        var toLocal = await _client.PostAsync($"api/v1/document-stores/{local.Id}/files", FileApiTests.Upload("brief.md", "hi"u8.ToArray()), Ct);
        var empty = await _client.PostAsync($"api/v1/document-stores/{uploaded.Id}/files", FileApiTests.Upload("brief.md", []), Ct);
        var wrongType = await _client.PostAsync($"api/v1/document-stores/{uploaded.Id}/files", FileApiTests.Upload("tool.exe", "x"u8.ToArray()), Ct);
        var deleteLocal = await _client.DeleteAsync($"api/v1/document-stores/{local.Id}/files?path=top.md", Ct);

        await ProjectApiTests.AssertProblemAsync(toLocal, "file");
        await ProjectApiTests.AssertProblemAsync(empty, "file");
        Assert.Equal(HttpStatusCode.BadRequest, wrongType.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, deleteLocal.StatusCode);
        Assert.True(File.Exists(Path.Join(_factory.DocumentsDirectory, "top.md")));
    }

    [Fact]
    public async Task Files_OtherWorkspace_Is404()
    {
        var store = await CreateAsync(Input("Uploads", kind: DocumentStoreKind.Uploaded, root: null));
        var other = await _factory.SignedInClientAsync("bob@flowchemy.test");

        var upload = await other.PostAsync($"api/v1/document-stores/{store.Id}/files", FileApiTests.Upload("brief.md", "hi"u8.ToArray()), Ct);
        var delete = await other.DeleteAsync($"api/v1/document-stores/{store.Id}/files?path=brief.md", Ct);

        Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.NotFound), (upload.StatusCode, delete.StatusCode));
    }

    [Fact]
    public async Task Create_ConfidentialLabel_IsKept()
    {
        var store = await CreateAsync(Input("Secret", kind: DocumentStoreKind.Uploaded, root: null) with { Sensitivity = Flowchemy.Web.Client.Api.StoreSensitivity.Confidential });

        Assert.Equal(Flowchemy.Web.Client.Api.StoreSensitivity.Confidential, store.Sensitivity);
    }

    private static DocumentStoreInputDto Input(
        string name, DocumentStoreKind kind = DocumentStoreKind.Local, string? root = "Documents", string? folder = null,
        bool subfolders = false, bool canAdd = false, IReadOnlyList<string>? fileTypes = null) =>
        new(name, null, kind, root, folder, subfolders, canAdd, fileTypes);

    private async Task<DocumentStoreDto> CreateAsync(DocumentStoreInputDto input)
    {
        var response = await _client.PostAsJsonAsync("api/v1/document-stores", input, Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<DocumentStoreDto>(Ct))!;
    }

    private void Write(string relative, string text)
    {
        var path = Path.Join(_factory.DocumentsDirectory, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }
}
