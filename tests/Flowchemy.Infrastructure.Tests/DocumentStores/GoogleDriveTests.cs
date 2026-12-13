using System.Net;
using Flowchemy.Infrastructure.Data;
using Flowchemy.Infrastructure.DocumentStores;
using Flowchemy.Infrastructure.Vaults;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Flowchemy.Infrastructure.Tests.DocumentStores;

/// <summary>
/// Google Drive stores (Q15) over plain HTTPS: the least scope with PKCE, paths resolved folder by folder, Google's own
/// file types offered as Office files, and adding that never overwrites.
/// </summary>
public sealed class GoogleDriveTests : IDisposable
{
    private const string Api = "https://drive.test/v3/";
    private const string Upload = "https://upload.test/v3/";
    private const string TokenEndpoint = "https://token.test/token";
    private readonly FakeMicrosoft _google = new();
    private readonly TestDatabase _database = new();
    private readonly DocumentStoreVault _vault = new(new EphemeralDataProtectionProvider());
    private readonly Guid _workspaceId;

    public GoogleDriveTests() => _workspaceId = _database.AddWorkspace();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _database.Dispose();
        _google.Dispose();
    }

    [Fact]
    public void AuthorizeUri_AsksForReadOrReadWriteWithPkceAndOffline()
    {
        var read = Client().AuthorizeUri("state-1", "challenge-1", "https://flowchemy.test/oauth/google-drive", allowAdding: false).AbsoluteUri;
        var write = Client().AuthorizeUri("state-1", "challenge-1", "https://flowchemy.test/oauth/google-drive", allowAdding: true).AbsoluteUri;

        Assert.StartsWith("https://auth.test/authorize?client_id=google-id&response_type=code", read, StringComparison.Ordinal);
        Assert.Contains("scope=https%3A%2F%2Fwww.googleapis.com%2Fauth%2Fdrive.readonly&", read, StringComparison.Ordinal);
        Assert.Contains("scope=https%3A%2F%2Fwww.googleapis.com%2Fauth%2Fdrive&", write, StringComparison.Ordinal);
        Assert.Contains("code_challenge=challenge-1&code_challenge_method=S256&access_type=offline", read, StringComparison.Ordinal);
        Assert.DoesNotContain("google-secret", read, StringComparison.Ordinal);
    }

    [Fact]
    public void IsConfigured_WithoutClientId_IsFalse() =>
        Assert.False(new GoogleDriveClient(new HttpClient(_google), Microsoft.Extensions.Options.Options.Create(new DocumentStoreOptions())).IsConfigured);

    [Fact]
    public async Task Browse_Folder_ResolvesByNameAndOffersGoogleFilesAsOffice()
    {
        AddStore("Contracts");
        _google.Respond = (method, uri) => Answer(method, uri, children: parent => parent switch
        {
            "root" => """{"files":[{"id":"f1","name":"Contracts","mimeType":"application/vnd.google-apps.folder"}]}""",
            _ => """
                {"files":[
                  {"id":"d1","name":"Offer","mimeType":"application/vnd.google-apps.document","modifiedTime":"2026-12-01T10:00:00Z"},
                  {"id":"p1","name":"notes.md","mimeType":"text/markdown","size":"12"},
                  {"id":"x1","name":"Form","mimeType":"application/vnd.google-apps.form"},
                  {"id":"b1","name":"bad:name.md","mimeType":"text/markdown","size":"1"}
                ]}
                """,
        });

        await using var db = _database.CreateContext(_workspaceId);
        var entries = await Provider(db).BrowseAsync(await db.DocumentStores.SingleAsync(Ct), null, Ct);

        Assert.Equal(["notes.md", "Offer.docx"], entries.Select(entry => entry.Name).Order(StringComparer.OrdinalIgnoreCase));
        Assert.Contains(_google.Requests, request => request.Uri.StartsWith(Api + "files?q=%27f1%27%20in%20parents", StringComparison.Ordinal) && request.Authorization == "Bearer access-1");
    }

    [Fact]
    public async Task OpenRead_GoogleDocument_ExportsAsWord()
    {
        AddStore(string.Empty);
        _google.Respond = (method, uri) => uri.Contains("/export?", StringComparison.Ordinal)
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) }
            : Answer(method, uri, children: _ => """{"files":[{"id":"d1","name":"Offer","mimeType":"application/vnd.google-apps.document"}]}""");

        await using var db = _database.CreateContext(_workspaceId);
        await using var stream = await Provider(db).OpenReadAsync(await db.DocumentStores.SingleAsync(Ct), "Offer.docx", Ct);

        Assert.Equal(3, stream.Length);
        Assert.Contains(_google.Requests, request => request.Uri.StartsWith(Api + "files/d1/export?mimeType=application%2Fvnd.openxmlformats", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Add_ExistingName_NeverOverwrites()
    {
        AddStore(string.Empty, canAdd: true);
        _google.Respond = (method, uri) => Answer(method, uri, children: _ => """{"files":[{"id":"a1","name":"summary.md","mimeType":"text/markdown","size":"3"}]}""");

        await using var db = _database.CreateContext(_workspaceId);
        var exception = await Assert.ThrowsAsync<DocumentStoreException>(() => Provider(db).AddAsync(db.DocumentStores.Single(), "Summary.md", new MemoryStream([1]), Ct));

        Assert.Equal(DocumentStoreError.AlreadyExists, exception.Error);
        Assert.DoesNotContain(_google.Requests, request => request.Uri.StartsWith(Upload, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Add_NewFile_UploadsIntoTheFolder()
    {
        AddStore(string.Empty, canAdd: true);
        _google.Respond = (method, uri) => uri.StartsWith(Upload, StringComparison.Ordinal)
            ? FakeMicrosoft.Json("""{"id":"n1"}""")
            : Answer(method, uri, children: _ => """{"files":[]}""");

        await using var db = _database.CreateContext(_workspaceId);
        await Provider(db).AddAsync(db.DocumentStores.Single(), "summary.md", new MemoryStream("hi"u8.ToArray()), Ct);

        var upload = Assert.Single(_google.Requests, request => request.Uri.StartsWith(Upload, StringComparison.Ordinal));
        Assert.Equal(HttpMethod.Post, upload.Method);
        Assert.Contains("\"name\":\"summary.md\"", upload.Body, StringComparison.Ordinal);
        Assert.Contains("\"parents\":[\"root\"]", upload.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Add_ReadOnlyConnection_IsRefused()
    {
        AddStore(string.Empty, canAdd: true, tokenAllowsAdding: false);

        await using var db = _database.CreateContext(_workspaceId);
        var exception = await Assert.ThrowsAsync<DocumentStoreException>(() => Provider(db).AddAsync(db.DocumentStores.Single(), "summary.md", new MemoryStream([1]), Ct));

        Assert.Equal(DocumentStoreError.NotConnected, exception.Error);
    }

    [Fact]
    public async Task Test_MissingFolder_SaysSo()
    {
        AddStore("Nope");
        _google.Respond = (method, uri) => Answer(method, uri, children: _ => """{"files":[]}""");

        await using var db = _database.CreateContext(_workspaceId);
        var result = await Provider(db).TestAsync(await db.DocumentStores.SingleAsync(Ct), Ct);

        Assert.False(result.Success);
        Assert.Contains("doesn't exist in this Google Drive", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RedeemCode_SendsTheVerifier_AndReadsTheScope()
    {
        _google.Respond = (_, _) => FakeMicrosoft.Tokens(scope: "https://www.googleapis.com/auth/drive");

        var tokens = await Client().RedeemCodeAsync("code-1", "verifier-1", "https://localhost:7080/oauth/google-drive", true, Ct);

        var request = Assert.Single(_google.Requests);
        Assert.Equal(TokenEndpoint, request.Uri);
        Assert.Contains("code_verifier=verifier-1", request.Body, StringComparison.Ordinal);
        Assert.Contains("grant_type=authorization_code", request.Body, StringComparison.Ordinal);
        Assert.True(tokens.AllowsAdding);
        Assert.Equal("Google Drive", Client().ServiceName);
        Assert.Equal(DocumentStoreKind.GoogleDrive, Client().Kind);
    }

    [Theory]
    [InlineData("""{"user":{"displayName":"Ada","emailAddress":"ada@example.test"}}""", "Ada")]
    [InlineData("""{"user":{"emailAddress":"ada@example.test"}}""", "ada@example.test")]
    [InlineData("""{"kind":"drive#about"}""", null)]
    [InlineData("not json", null)]
    public async Task AccountName_ReadsTheUser(string answer, string? expected)
    {
        _google.Respond = (_, _) => FakeMicrosoft.Json(answer);

        Assert.Equal(expected, await Client().AccountNameAsync("access-1", Ct));
    }

    [Fact]
    public async Task AccountName_Refused_IsNull()
    {
        _google.Respond = (_, _) => new HttpResponseMessage(System.Net.HttpStatusCode.Unauthorized);

        Assert.Null(await Client().AccountNameAsync("access-1", Ct));
    }

    private static DocumentStoreOptions Options() => new()
    {
        MaxFileBytes = 64,
        GoogleDrive = new GoogleDriveOptions
        {
            ClientId = "google-id",
            ClientSecret = "google-secret",
            AuthorizeEndpoint = new Uri("https://auth.test/authorize"),
            TokenEndpoint = new Uri(TokenEndpoint),
            ApiBase = new Uri(Api),
            UploadBase = new Uri(Upload),
        },
    };

    private static HttpResponseMessage Answer(HttpMethod method, string uri, Func<string, string> children)
    {
        if (method == HttpMethod.Post && uri == TokenEndpoint)
        {
            return FakeMicrosoft.Tokens(scope: "https://www.googleapis.com/auth/drive");
        }

        if (uri.StartsWith(Api + "files?q=", StringComparison.Ordinal))
        {
            var query = Uri.UnescapeDataString(new Uri(uri).Query);
            var parent = query[(query.IndexOf('\'', StringComparison.Ordinal) + 1)..];
            return FakeMicrosoft.Json(children(parent[..parent.IndexOf('\'', StringComparison.Ordinal)]));
        }

        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    private GoogleDriveClient Client() => new(new HttpClient(_google), Microsoft.Extensions.Options.Options.Create(Options()));

    private GoogleDriveStoreProvider Provider(FlowchemyDbContext db) => new(Client(), _vault, db, Microsoft.Extensions.Options.Options.Create(Options()));

    private void AddStore(string folder, bool canAdd = false, bool tokenAllowsAdding = true)
    {
        using var db = _database.CreateContext(_workspaceId);
        db.DocumentStores.Add(new DocumentStore
        {
            Id = Guid.NewGuid(),
            Name = "Drive",
            Kind = DocumentStoreKind.GoogleDrive,
            FileTypes = ".md,.docx",
            Folder = folder,
            CanAdd = canAdd,
            TokenAllowsAdding = tokenAllowsAdding,
            ProtectedToken = _vault.Protect("refresh-1"),
        });
        db.SaveChanges();
    }
}
