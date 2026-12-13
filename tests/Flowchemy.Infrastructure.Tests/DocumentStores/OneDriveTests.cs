using System.Net;
using Flowchemy.Infrastructure.Audit;
using Flowchemy.Infrastructure.Data;
using Flowchemy.Infrastructure.DocumentStores;
using Flowchemy.Infrastructure.Vaults;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Flowchemy.Infrastructure.Tests.DocumentStores;

/// <summary>
/// OneDrive stores (R1.40, Q20) over plain HTTPS: the sign-in with a one-time state and PKCE, the encrypted refresh
/// token that Microsoft may renew, Graph calls kept to the store's folder and rules, and errors in Flowchemy's own words.
/// </summary>
public sealed class OneDriveTests : IDisposable
{
    private const string Redirect = "https://flowchemy.test/oauth/onedrive";
    private const string Nonce = "browser-nonce-1";
    private readonly FakeMicrosoft _microsoft = new();
    private readonly TestDatabase _database = new();
    private readonly DocumentStoreVault _vault = new(new EphemeralDataProtectionProvider());
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
    private readonly Guid _workspaceId;

    public OneDriveTests() => _workspaceId = _database.AddWorkspace();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _database.Dispose();
        _microsoft.Dispose();
    }

    [Fact]
    public void AuthorizeUri_AsksForTheLeastScopeWithPkce()
    {
        var read = _microsoft.Client().AuthorizeUri("state-1", "challenge-1", Redirect, allowAdding: false).AbsoluteUri;
        var write = _microsoft.Client().AuthorizeUri("state-1", "challenge-1", Redirect, allowAdding: true).AbsoluteUri;

        Assert.StartsWith("https://login.test/common/oauth2/v2.0/authorize?client_id=client-id&response_type=code", read, StringComparison.Ordinal);
        Assert.Contains("scope=offline_access%20Files.Read&", read, StringComparison.Ordinal);
        Assert.Contains("code_challenge=challenge-1&code_challenge_method=S256", read, StringComparison.Ordinal);
        Assert.Contains("redirect_uri=https%3A%2F%2Fflowchemy.test%2Foauth%2Fonedrive", read, StringComparison.Ordinal);
        Assert.Contains("scope=offline_access%20Files.ReadWrite&", write, StringComparison.Ordinal);
        Assert.DoesNotContain("client-secret", read, StringComparison.Ordinal);
    }

    [Fact]
    public void Challenge_IsTheVerifiersSha256Base64Url()
    {
        // RFC 7636, appendix B.
        Assert.Equal("E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM", CloudSignIns.Challenge("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk"));
        Assert.Equal(43, CloudSignIns.Random().Length);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, DocumentStoreError.NotConnected)]
    [InlineData(HttpStatusCode.Unauthorized, DocumentStoreError.NotConnected)]
    [InlineData(HttpStatusCode.InternalServerError, DocumentStoreError.Unavailable)]
    public async Task Refresh_ErrorAnswer_IsFlowchemysOwnMessage(HttpStatusCode status, DocumentStoreError error)
    {
        _microsoft.Respond = (_, _) => FakeMicrosoft.Json("""{"error":"invalid_grant","error_description":"AADSTS secret detail"}""", status);

        var exception = await Assert.ThrowsAsync<DocumentStoreException>(() => _microsoft.Client().RefreshAsync("refresh-1", false, Ct));

        Assert.Equal(error, exception.Error);
        Assert.DoesNotContain("AADSTS", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Refresh_SendsTheSecretOnlyToTheTokenEndpoint()
    {
        _microsoft.Respond = (_, _) => FakeMicrosoft.Tokens(scope: "Files.ReadWrite offline_access");

        var tokens = await _microsoft.Client().RefreshAsync("refresh-1", true, Ct);

        Assert.Equal(("access-1", "refresh-2", true), (tokens.AccessToken, tokens.RefreshToken, tokens.AllowsAdding));
        var request = Assert.Single(_microsoft.Requests);
        Assert.Equal("https://login.test/common/oauth2/v2.0/token", request.Uri);
        Assert.Contains("grant_type=refresh_token", request.Body, StringComparison.Ordinal);
        Assert.Contains("client_secret=client-secret", request.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Refresh_AnswerWithoutTokens_IsUnavailable()
    {
        _microsoft.Respond = (_, _) => FakeMicrosoft.Json("""{"token_type":"Bearer"}""");

        var exception = await Assert.ThrowsAsync<DocumentStoreException>(() => _microsoft.Client().RefreshAsync("refresh-1", false, Ct));

        Assert.Equal(DocumentStoreError.Unavailable, exception.Error);
    }

    public static TheoryData<string> UnreadableAnswers => new() { "not json", "too large", "breaks off", "too large unannounced" };

    [Theory]
    [MemberData(nameof(UnreadableAnswers))]
    public async Task Refresh_UnreadableAnswer_IsUnavailable(string answer)
    {
        _microsoft.Respond = (_, _) => Unreadable(answer);

        var exception = await Assert.ThrowsAsync<DocumentStoreException>(() => _microsoft.Client().RefreshAsync("refresh-1", false, Ct));

        Assert.Equal(DocumentStoreError.Unavailable, exception.Error);
    }

    [Theory]
    [MemberData(nameof(UnreadableAnswers))]
    public async Task Connect_UnreadableTokenAnswer_FailsAndStoresNothing(string answer)
    {
        _microsoft.Respond = (_, _) => Unreadable(answer);
        var connector = Connector();
        var state = Query(connector.Begin(AddStore(string.Empty, token: null), null, Redirect, Nonce), "state");

        Assert.Equal(CloudConnectOutcome.Failed, await connector.CompleteAsync(DocumentStoreKind.OneDrive, state, "code-1", null, Nonce, null, Ct));
        await using var db = _database.CreateContext(_workspaceId);
        Assert.Null((await db.DocumentStores.SingleAsync(Ct)).ProtectedToken);
    }

    [Theory]
    [MemberData(nameof(UnreadableAnswers))]
    public async Task Connect_UnreadableAccountAnswer_ConnectsWithoutTheName(string answer)
    {
        _microsoft.Respond = (_, uri) => uri.Contains("/token", StringComparison.Ordinal) ? FakeMicrosoft.Tokens() : Unreadable(answer);
        var connector = Connector();
        var state = Query(connector.Begin(AddStore(string.Empty, token: null), null, Redirect, Nonce), "state");

        Assert.Equal(CloudConnectOutcome.Connected, await connector.CompleteAsync(DocumentStoreKind.OneDrive, state, "code-1", null, Nonce, null, Ct));
        await using var db = _database.CreateContext(_workspaceId);
        Assert.Null((await db.DocumentStores.SingleAsync(Ct)).Account);
    }

    [Theory]
    [MemberData(nameof(UnreadableAnswers))]
    public async Task Browse_UnreadableAnswer_IsUnavailable(string answer)
    {
        AddStore(string.Empty, token: "refresh-1");
        _microsoft.Respond = (_, uri) => uri.Contains("/token", StringComparison.Ordinal) ? FakeMicrosoft.Tokens() : Unreadable(answer);
        await using var db = _database.CreateContext(_workspaceId);
        var store = await db.DocumentStores.SingleAsync(Ct);

        var exception = await Assert.ThrowsAsync<DocumentStoreException>(() => Provider(db).BrowseAsync(store, null, Ct));

        Assert.Equal(DocumentStoreError.Unavailable, exception.Error);
    }

    [Fact]
    public async Task ReadJson_AtTheLimit_IsRead()
    {
        var padding = new string(' ', OneDriveClient.MaxJsonBytes - 2);
        using var response = FakeMicrosoft.Json("{}" + padding);

        using var json = await OneDriveClient.ReadJsonAsync(response, Ct);

        Assert.Equal(System.Text.Json.JsonValueKind.Object, json.RootElement.ValueKind);
    }

    [Fact]
    public async Task Refresh_AppNotConfigured_IsUnavailable()
    {
        var client = _microsoft.Client(new DocumentStoreOptions());

        Assert.False(client.IsConfigured);
        var exception = await Assert.ThrowsAsync<DocumentStoreException>(() => client.RefreshAsync("refresh-1", false, Ct));
        Assert.Equal(DocumentStoreError.Unavailable, exception.Error);
        Assert.Empty(_microsoft.Requests);
    }

    [Fact]
    public async Task Browse_ConnectedStore_ListsItsFolderWithAFreshToken()
    {
        var store = AddStore("Contracts", token: "refresh-1");
        _microsoft.Respond = (method, uri) => uri.Contains("/token", StringComparison.Ordinal)
            ? FakeMicrosoft.Tokens()
            : FakeMicrosoft.Json("""
                {"value":[
                  {"name":"offer.md","size":12,"file":{},"lastModifiedDateTime":"2026-12-01T10:00:00Z"},
                  {"name":"photo.png","size":5,"file":{}},
                  {"name":"Old","folder":{"childCount":2}},
                  {"name":".hidden.md","size":1,"file":{}},
                  {"name":"bad:name.md","size":1,"file":{}}
                ]}
                """);

        await using var db = _database.CreateContext(_workspaceId);
        var entries = await Provider(db).BrowseAsync(await db.DocumentStores.SingleAsync(Ct), null, Ct);

        Assert.Equal([("offer.md", 12L)], entries.Select(entry => (entry.Name, entry.Size ?? 0)));
        var graph = _microsoft.Requests[^1];
        Assert.StartsWith("https://graph.test/v1.0/me/drive/root:/Contracts:/children?", graph.Uri, StringComparison.Ordinal);
        Assert.Equal("Bearer access-1", graph.Authorization);
    }

    [Fact]
    public async Task Browse_RenewedRefreshToken_IsStoredEncrypted()
    {
        AddStore(string.Empty, token: "refresh-1");
        _microsoft.Respond = (_, uri) => uri.Contains("/token", StringComparison.Ordinal) ? FakeMicrosoft.Tokens(refresh: "refresh-2") : FakeMicrosoft.Json("""{"value":[]}""");

        await using (var db = _database.CreateContext(_workspaceId))
        {
            await Provider(db).BrowseAsync(await db.DocumentStores.SingleAsync(Ct), null, Ct);
        }

        await using var check = _database.CreateContext(_workspaceId);
        var stored = (await check.DocumentStores.SingleAsync(Ct)).ProtectedToken!;
        Assert.DoesNotContain("refresh-2", stored, StringComparison.Ordinal);
        Assert.Equal("refresh-2", _vault.Unprotect(stored));
        Assert.Equal("https://graph.test/v1.0/me/drive/root/children?$select=name,size,file,folder,lastModifiedDateTime&$top=1000", _microsoft.Requests[^1].Uri);
    }

    [Fact]
    public async Task Browse_NotConnected_SaysSoWithoutCallingMicrosoft()
    {
        AddStore(string.Empty, token: null);
        await using var db = _database.CreateContext(_workspaceId);

        var exception = await Assert.ThrowsAsync<DocumentStoreException>(async () => await Provider(db).BrowseAsync(await db.DocumentStores.SingleAsync(Ct), null, Ct));

        Assert.Equal(DocumentStoreError.NotConnected, exception.Error);
        Assert.Empty(_microsoft.Requests);
    }

    [Fact]
    public async Task Browse_TokenOfAnotherKeyRing_AsksToConnectAgain()
    {
        AddStore(string.Empty, token: null, protectedToken: new DocumentStoreVault(new EphemeralDataProtectionProvider()).Protect("refresh-1"));
        await using var db = _database.CreateContext(_workspaceId);

        var exception = await Assert.ThrowsAsync<DocumentStoreException>(async () => await Provider(db).BrowseAsync(await db.DocumentStores.SingleAsync(Ct), null, Ct));

        Assert.Equal(DocumentStoreError.NotConnected, exception.Error);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, DocumentStoreError.NotFound)]
    [InlineData(HttpStatusCode.Unauthorized, DocumentStoreError.NotConnected)]
    [InlineData(HttpStatusCode.Forbidden, DocumentStoreError.NotConnected)]
    [InlineData(HttpStatusCode.BadGateway, DocumentStoreError.Unavailable)]
    public async Task Browse_GraphError_IsFlowchemysOwnMessage(HttpStatusCode status, DocumentStoreError error)
    {
        AddStore(string.Empty, token: "refresh-1");
        _microsoft.Respond = (_, uri) => uri.Contains("/token", StringComparison.Ordinal) ? FakeMicrosoft.Tokens(refresh: "refresh-1") : FakeMicrosoft.Json("""{"error":{"message":"graph secret detail"}}""", status);
        await using var db = _database.CreateContext(_workspaceId);

        var exception = await Assert.ThrowsAsync<DocumentStoreException>(async () => await Provider(db).BrowseAsync(await db.DocumentStores.SingleAsync(Ct), null, Ct));

        Assert.Equal(error, exception.Error);
        Assert.DoesNotContain("secret detail", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Browse_Unreachable_IsUnavailable()
    {
        AddStore(string.Empty, token: "refresh-1");
        _microsoft.Respond = (_, uri) => uri.Contains("/token", StringComparison.Ordinal) ? FakeMicrosoft.Tokens(refresh: "refresh-1") : throw new HttpRequestException("socket detail");
        await using var db = _database.CreateContext(_workspaceId);

        var exception = await Assert.ThrowsAsync<DocumentStoreException>(async () => await Provider(db).BrowseAsync(await db.DocumentStores.SingleAsync(Ct), null, Ct));

        Assert.Equal((DocumentStoreError.Unavailable, "Flowchemy can't reach OneDrive right now."), (exception.Error, exception.Message));
    }

    [Theory]
    [InlineData("""{"name":"Contracts","folder":{}}""", HttpStatusCode.OK, false, true)]
    [InlineData("""{"name":"Contracts","file":{}}""", HttpStatusCode.OK, false, false)]
    [InlineData("""{}""", HttpStatusCode.NotFound, false, false)]
    [InlineData("""{"name":"Contracts","folder":{}}""", HttpStatusCode.OK, true, false)]
    public async Task Test_ChecksTheFolderAndThePermission(string answer, HttpStatusCode status, bool canAdd, bool success)
    {
        AddStore("Contracts", token: "refresh-1", canAdd: canAdd);
        _microsoft.Respond = (_, uri) => uri.Contains("/token", StringComparison.Ordinal) ? FakeMicrosoft.Tokens(refresh: "refresh-1") : FakeMicrosoft.Json(answer, status);
        await using var db = _database.CreateContext(_workspaceId);

        var result = await Provider(db).TestAsync(await db.DocumentStores.SingleAsync(Ct), Ct);

        Assert.Equal(success, result.Success);
    }

    [Fact]
    public async Task OpenRead_SmallFile_ReadsItsContent()
    {
        AddStore(string.Empty, token: "refresh-1");
        _microsoft.Respond = (_, uri) =>
            uri.Contains("/token", StringComparison.Ordinal) ? FakeMicrosoft.Tokens(refresh: "refresh-1")
            : uri.Contains("/content", StringComparison.Ordinal) ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("hello") }
            : FakeMicrosoft.Json("""{"size":5,"file":{}}""");
        await using var db = _database.CreateContext(_workspaceId);

        await using var stream = await Provider(db).OpenReadAsync(await db.DocumentStores.SingleAsync(Ct), "notes.md", Ct);

        Assert.Equal("hello", await new StreamReader(stream).ReadToEndAsync(Ct));
    }

    [Theory]
    [InlineData("""{"size":500,"file":{}}""", DocumentStoreError.TooLarge)]
    [InlineData("""{"folder":{}}""", DocumentStoreError.NotFound)]
    public async Task OpenRead_TooLargeOrNotAFile_IsRefused(string metadata, DocumentStoreError error)
    {
        AddStore(string.Empty, token: "refresh-1");
        _microsoft.Respond = (_, uri) => uri.Contains("/token", StringComparison.Ordinal) ? FakeMicrosoft.Tokens(refresh: "refresh-1") : FakeMicrosoft.Json(metadata);
        await using var db = _database.CreateContext(_workspaceId);

        var exception = await Assert.ThrowsAsync<DocumentStoreException>(async () => await Provider(db).OpenReadAsync(await db.DocumentStores.SingleAsync(Ct), "notes.md", Ct));

        Assert.Equal(error, exception.Error);
    }

    [Fact]
    public async Task Add_NewFile_UploadsWithoutOverwriting()
    {
        AddStore("Out", token: "refresh-1", canAdd: true, tokenAllowsAdding: true);
        _microsoft.Respond = (method, uri) => uri.Contains("/token", StringComparison.Ordinal) ? FakeMicrosoft.Tokens(refresh: "refresh-1", scope: "Files.ReadWrite") : FakeMicrosoft.Json("""{"folder":{}}""");
        await using var db = _database.CreateContext(_workspaceId);

        await Provider(db).AddAsync(await db.DocumentStores.SingleAsync(Ct), "report.md", new MemoryStream("hi"u8.ToArray()), Ct);

        var upload = _microsoft.Requests[^1];
        Assert.Equal((HttpMethod.Put, "https://graph.test/v1.0/me/drive/root:/Out/report.md:/content?@microsoft.graph.conflictBehavior=fail", "hi"), (upload.Method, upload.Uri, upload.Body));
    }

    [Fact]
    public async Task Add_ExistingFile_IsAlreadyExists()
    {
        AddStore(string.Empty, token: "refresh-1", canAdd: true, tokenAllowsAdding: true);
        _microsoft.Respond = (method, uri) =>
            uri.Contains("/token", StringComparison.Ordinal) ? FakeMicrosoft.Tokens(refresh: "refresh-1", scope: "Files.ReadWrite")
            : method == HttpMethod.Put ? FakeMicrosoft.Json("""{"error":{"code":"nameAlreadyExists"}}""", HttpStatusCode.Conflict)
            : FakeMicrosoft.Json("""{"folder":{}}""");
        await using var db = _database.CreateContext(_workspaceId);

        var exception = await Assert.ThrowsAsync<DocumentStoreException>(async () => await Provider(db).AddAsync(await db.DocumentStores.SingleAsync(Ct), "report.md", new MemoryStream("hi"u8.ToArray()), Ct));

        Assert.Equal(DocumentStoreError.AlreadyExists, exception.Error);
    }

    [Fact]
    public async Task Add_ConnectionOnlyReads_AsksToConnectAgain()
    {
        AddStore(string.Empty, token: "refresh-1", canAdd: true, tokenAllowsAdding: false);
        await using var db = _database.CreateContext(_workspaceId);

        var exception = await Assert.ThrowsAsync<DocumentStoreException>(async () => await Provider(db).AddAsync(await db.DocumentStores.SingleAsync(Ct), "report.md", new MemoryStream("hi"u8.ToArray()), Ct));

        Assert.Equal(DocumentStoreError.NotConnected, exception.Error);
        Assert.Empty(_microsoft.Requests);
    }

    [Fact]
    public async Task Add_MissingFolder_IsNotCreated()
    {
        AddStore(string.Empty, token: "refresh-1", canAdd: true, tokenAllowsAdding: true, subfolders: true);
        _microsoft.Respond = (_, uri) => uri.Contains("/token", StringComparison.Ordinal) ? FakeMicrosoft.Tokens(refresh: "refresh-1") : new HttpResponseMessage(HttpStatusCode.NotFound);
        await using var db = _database.CreateContext(_workspaceId);

        var exception = await Assert.ThrowsAsync<DocumentStoreException>(async () => await Provider(db).AddAsync(await db.DocumentStores.SingleAsync(Ct), "New/report.md", new MemoryStream("hi"u8.ToArray()), Ct));

        Assert.Equal(DocumentStoreError.NotFound, exception.Error);
        Assert.DoesNotContain(_microsoft.Requests, request => request.Method == HttpMethod.Put);
    }

    [Fact]
    public async Task Connect_FullSignIn_StoresTheTokenEncryptedWithTheAccountAndAudits()
    {
        var store = AddStore("Contracts", token: null);
        _microsoft.Respond = (_, uri) => uri.Contains("/token", StringComparison.Ordinal)
            ? FakeMicrosoft.Tokens(refresh: "refresh-from-code", scope: "Files.Read")
            : FakeMicrosoft.Json("""{"owner":{"user":{"displayName":"Ada Lovelace"}}}""");
        var connector = Connector();

        var signIn = connector.Begin(store, "user-1", Redirect, Nonce);
        var state = Query(signIn, "state");
        var outcome = await connector.CompleteAsync(DocumentStoreKind.OneDrive, state, "code-1", null, Nonce, "127.0.0.1", Ct);

        Assert.Equal(CloudConnectOutcome.Connected, outcome);
        var redeem = _microsoft.Requests[0];
        Assert.Contains("grant_type=authorization_code", redeem.Body, StringComparison.Ordinal);
        Assert.Contains("code_verifier=", redeem.Body, StringComparison.Ordinal);
        await using var db = _database.CreateContext(_workspaceId);
        var saved = await db.DocumentStores.SingleAsync(Ct);
        Assert.Equal(("refresh-from-code", "Ada Lovelace", false), (_vault.Unprotect(saved.ProtectedToken!), saved.Account, saved.TokenAllowsAdding));
        var audit = await db.AuditEvents.SingleAsync(Ct);
        Assert.Equal((AuditEventTypes.DocumentStoreConnected, "Contracts", "user-1"), (audit.Type, audit.Subject, audit.UserId));
        Assert.Equal(CloudConnectOutcome.Expired, await connector.CompleteAsync(DocumentStoreKind.OneDrive, state, "code-1", null, Nonce, null, Ct));
    }

    [Fact]
    public async Task Connect_VerifierMatchesTheChallenge()
    {
        var store = AddStore(string.Empty, token: null);
        _microsoft.Respond = (_, uri) => uri.Contains("/token", StringComparison.Ordinal) ? FakeMicrosoft.Tokens() : FakeMicrosoft.Json("{}");
        var connector = Connector();

        var signIn = connector.Begin(store, null, Redirect, Nonce);
        await connector.CompleteAsync(DocumentStoreKind.OneDrive, Query(signIn, "state"), "code-1", null, Nonce, null, Ct);

        var verifier = Uri.UnescapeDataString(_microsoft.Requests[0].Body!.Split('&').Single(part => part.StartsWith("code_verifier=", StringComparison.Ordinal))["code_verifier=".Length..]);
        Assert.Equal(Query(signIn, "code_challenge"), CloudSignIns.Challenge(verifier));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("forged-state")]
    public async Task Connect_UnknownState_IsExpiredAndCallsNothing(string? state)
    {
        Assert.Equal(CloudConnectOutcome.Expired, await Connector().CompleteAsync(DocumentStoreKind.OneDrive, state, "code-1", null, Nonce, null, Ct));
        Assert.Empty(_microsoft.Requests);
    }

    [Fact]
    public async Task Connect_AfterTenMinutes_IsExpired()
    {
        var connector = Connector();
        var state = Query(connector.Begin(AddStore(string.Empty, token: null), null, Redirect, Nonce), "state");

        _time.Advance(CloudSignIns.Lifetime + TimeSpan.FromSeconds(1));

        Assert.Equal(CloudConnectOutcome.Expired, await connector.CompleteAsync(DocumentStoreKind.OneDrive, state, "code-1", null, Nonce, null, Ct));
    }

    [Fact]
    public async Task Connect_SecondSignInForTheStore_ReplacesTheFirst()
    {
        var store = AddStore(string.Empty, token: null);
        var connector = Connector();
        var first = Query(connector.Begin(store, null, Redirect, Nonce), "state");
        connector.Begin(store, null, Redirect, Nonce);

        Assert.Equal(CloudConnectOutcome.Expired, await connector.CompleteAsync(DocumentStoreKind.OneDrive, first, "code-1", null, Nonce, null, Ct));
    }

    [Fact]
    public async Task Connect_Cancelled_StoresNothing()
    {
        var connector = Connector();
        var state = Query(connector.Begin(AddStore(string.Empty, token: null), null, Redirect, Nonce), "state");

        Assert.Equal(CloudConnectOutcome.Cancelled, await connector.CompleteAsync(DocumentStoreKind.OneDrive, state, null, "access_denied", Nonce, null, Ct));
        Assert.Empty(_microsoft.Requests);
    }

    [Fact]
    public async Task Connect_CodeRefused_FailsAndStoresNothing()
    {
        _microsoft.Respond = (_, _) => FakeMicrosoft.Json("""{"error":"invalid_grant"}""", HttpStatusCode.BadRequest);
        var connector = Connector();
        var state = Query(connector.Begin(AddStore(string.Empty, token: null), null, Redirect, Nonce), "state");

        Assert.Equal(CloudConnectOutcome.Failed, await connector.CompleteAsync(DocumentStoreKind.OneDrive, state, "code-1", null, Nonce, null, Ct));
        await using var db = _database.CreateContext(_workspaceId);
        Assert.Null((await db.DocumentStores.SingleAsync(Ct)).ProtectedToken);
    }

    [Fact]
    public async Task Connect_StoreDeletedMeanwhile_Fails()
    {
        var store = AddStore(string.Empty, token: null);
        var connector = Connector();
        var state = Query(connector.Begin(store, null, Redirect, Nonce), "state");
        await using (var db = _database.CreateContext(_workspaceId))
        {
            db.DocumentStores.Remove(await db.DocumentStores.SingleAsync(Ct));
            await db.SaveChangesAsync(Ct);
        }

        Assert.Equal(CloudConnectOutcome.Failed, await connector.CompleteAsync(DocumentStoreKind.OneDrive, state, "code-1", null, Nonce, null, Ct));
    }

    [Fact]
    public void Connect_AppNotConfigured_IsRefused()
    {
        var connector = new CloudDriveConnector([_microsoft.Client(new DocumentStoreOptions())], new CloudSignIns(_time), _vault, _database.Options, _time);

        var exception = Assert.Throws<DocumentStoreException>(() => connector.Begin(AddStore(string.Empty, token: null), null, Redirect, Nonce));

        Assert.Equal(DocumentStoreError.Unavailable, exception.Error);
    }

    [Fact]
    public void SignIns_TooManyAtOnce_AreRefused()
    {
        var signIns = new CloudSignIns(_time);
        for (var i = 0; i < CloudSignIns.MaxPending; i++)
        {
            signIns.Begin(new CloudSignIn(DocumentStoreKind.OneDrive, Guid.NewGuid(), Guid.NewGuid(), null, "v", Redirect, false, "00", default));
        }

        Assert.Throws<DocumentStoreException>(() => signIns.Begin(new CloudSignIn(DocumentStoreKind.OneDrive, _workspaceId, Guid.NewGuid(), null, "v", Redirect, false, "00", default)));
        Assert.Null(signIns.Take(new string('x', 200), Nonce));
    }

    [Fact]
    public void SignIns_OneWorkspace_CantTakeEveryPlace()
    {
        var signIns = new CloudSignIns(_time);
        for (var i = 0; i < CloudSignIns.MaxPendingPerWorkspace; i++)
        {
            signIns.Begin(new CloudSignIn(DocumentStoreKind.OneDrive, _workspaceId, Guid.NewGuid(), null, "v", Redirect, false, "00", default));
        }

        Assert.Throws<DocumentStoreException>(() => signIns.Begin(new CloudSignIn(DocumentStoreKind.OneDrive, _workspaceId, Guid.NewGuid(), null, "v", Redirect, false, "00", default)));
        Assert.NotNull(signIns.Begin(new CloudSignIn(DocumentStoreKind.OneDrive, Guid.NewGuid(), Guid.NewGuid(), null, "v", Redirect, false, "00", default)));
    }

    // RFC 9700 4.7: a sign-in link forwarded to someone else must not connect their drive to this store.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("another-browser")]
    public async Task Connect_InAnotherBrowser_IsExpiredAndUsesTheStateUp(string? nonce)
    {
        var connector = Connector();
        var state = Query(connector.Begin(AddStore(string.Empty, token: null), null, Redirect, Nonce), "state");

        Assert.Equal(CloudConnectOutcome.Expired, await connector.CompleteAsync(DocumentStoreKind.OneDrive, state, "code-1", null, nonce, null, Ct));
        Assert.Equal(CloudConnectOutcome.Expired, await connector.CompleteAsync(DocumentStoreKind.OneDrive, state, "code-1", null, Nonce, null, Ct));
        Assert.Empty(_microsoft.Requests);
    }

    private CloudDriveConnector Connector() => new([_microsoft.Client()], new CloudSignIns(_time), _vault, _database.Options, _time);

    private OneDriveStoreProvider Provider(FlowchemyDbContext db) =>
        new(_microsoft.Client(), _vault, db, Options.Create(FakeMicrosoft.Options()));

    private DocumentStore AddStore(
        string folder, string? token, bool canAdd = false, bool tokenAllowsAdding = false, bool subfolders = false, string? protectedToken = null)
    {
        using var db = _database.CreateContext(_workspaceId);
        var store = new DocumentStore
        {
            Id = Guid.NewGuid(),
            Name = "Contracts",
            Kind = DocumentStoreKind.OneDrive,
            Folder = folder,
            CanAdd = canAdd,
            IncludeSubfolders = subfolders,
            TokenAllowsAdding = tokenAllowsAdding,
            ProtectedToken = protectedToken ?? (token is null ? null : _vault.Protect(token)),
        };
        db.DocumentStores.Add(store);
        db.SaveChanges();
        return store;
    }

    // An answer Flowchemy must refuse: not JSON, larger than the limit (announced or not), or one that breaks off.
    private static HttpResponseMessage Unreadable(string answer) => answer switch
    {
        "not json" => FakeMicrosoft.Json("<html>Sign-in error</html>"),
        "too large" => FakeMicrosoft.Json("{\"a\":\"" + new string('x', OneDriveClient.MaxJsonBytes) + "\"}"),
        "too large unannounced" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new EndlessStream()) },
        _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new BrokenStream()) },
    };

    private static string Query(Uri uri, string name) =>
        Uri.UnescapeDataString(uri.Query.TrimStart('?').Split('&').Single(part => part.StartsWith(name + "=", StringComparison.Ordinal))[(name.Length + 1)..]);

    // A body of unknown length that never ends.
    private sealed class EndlessStream : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            Array.Fill(buffer, (byte)' ', offset, count);
            return count;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    // A body whose connection drops while it is read.
    private sealed class BrokenStream : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) => throw new IOException("The connection dropped.");

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
