using System.Net;
using System.Net.Http.Json;
using NeuRail.Core.Data;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.DocumentStores;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Editor;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DocumentStoreKind = NeuRail.Web.Client.Api.DocumentStoreKind;

namespace NeuRail.Web.Tests.Api;

/// <summary>Opening a joined row's photo (R6.13): one file of a store, by the store's own rules, always as a download.</summary>
public sealed class StoreFileDownloadTests : IAsyncLifetime
{
    private readonly NeuRailAppFactory _factory = new();
    private HttpClient _client = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _client = await _factory.SignedInClientAsync("ada@neurail.test");
        var data = Path.Join(_factory.DocumentsDirectory, "HR");
        Directory.CreateDirectory(Path.Join(data, "photos"));
        await File.WriteAllTextAsync(Path.Join(data, "photos", "101.jpg"), "a photo", Ct);
        await File.WriteAllTextAsync(Path.Join(data, "photos", "page.html"), "<script>alert(1)</script>", Ct);
        await File.WriteAllTextAsync(Path.Join(data, "photos", "tool.exe"), "x", Ct);
        await File.WriteAllTextAsync(Path.Join(data, "people.csv"), "name,salary\nAna,99", Ct);
        await File.WriteAllTextAsync(Path.Join(data, "hr.db"), "x", Ct);
        await File.WriteAllTextAsync(Path.Join(_factory.DocumentsDirectory, "outside.jpg"), "outside", Ct);
        await StoreAsync("HR", Sensitivity.Internal);
        await StoreAsync("Secret", Sensitivity.Confidential);
    }

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    // The browser offers a link for what the server hands out, no more: two projects say it, so this holds them together.
    [Theory]
    [InlineData("a.jpg")]
    [InlineData("a.pdf")]
    [InlineData("a.csv")]
    [InlineData("a.TSV")]
    [InlineData("a.xlsx")]
    [InlineData("a.db")]
    [InlineData("a.sqlite")]
    [InlineData("a.SQLite3")]
    public void Links_AreOfferedForWhatIsHandedOut(string file) =>
        Assert.Equal(StorePaths.HoldsRows(file), StoreLinks.Pieces($"| $store:HR/{file} |").All(piece => piece.Address is null));

    [Fact]
    public async Task Get_AFile_IsADownloadAndAudited()
    {
        var response = await GetAsync("HR", "photos/101.jpg");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("a photo", await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal(["HR: photos/101.jpg"], await AuditAsync());
    }

    [Fact]
    public async Task Get_AnyFile_IsNeverShownInline()
    {
        foreach (var path in new[] { "photos/101.jpg", "photos/page.html" })
        {
            var response = await GetAsync("HR", path);

            Assert.Equal((path, "application/octet-stream", "attachment"), (path, response.Content.Headers.ContentType?.MediaType, response.Content.Headers.ContentDisposition?.DispositionType));
            Assert.Equal(["nosniff"], response.Headers.GetValues("X-Content-Type-Options"));
        }
    }

    [Fact]
    public async Task Get_WhatTheStoreDoesNotOffer_IsRefused()
    {
        foreach (var path in new[] { "../outside.jpg", "photos/../../outside.jpg", "photos\\..\\..\\outside.jpg", "photos/tool.exe", "photos", string.Empty })
        {
            Assert.Equal((path, HttpStatusCode.BadRequest), (path, (await GetAsync("HR", path)).StatusCode));
        }

        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync("HR", "photos/999.jpg")).StatusCode);
        Assert.Empty(await AuditAsync());
    }

    // A table's rows are masked wherever a run shows them: handing out the file would show them all.
    [Fact]
    public async Task Get_ATableOrADatabase_IsRefused()
    {
        foreach (var path in new[] { "people.csv", "PEOPLE.CSV", "/people.csv/", " people.csv ", "hr.db" })
        {
            Assert.Equal((path, HttpStatusCode.Forbidden), (path, (await GetAsync("HR", path)).StatusCode));
        }

        // Windows reads a name with a dot or a stream after it as the file itself.
        foreach (var path in new[] { "people.csv.", "people.csv::$DATA" })
        {
            Assert.Equal((path, HttpStatusCode.BadRequest), (path, (await GetAsync("HR", path)).StatusCode));
        }

        Assert.Empty(await AuditAsync());
    }

    [Fact]
    public async Task Get_AConfidentialStore_IsRefused() =>
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync("Secret", "photos/101.jpg")).StatusCode);

    [Fact]
    public async Task Get_UnknownStoreOrAnotherWorkspace_Is404()
    {
        var other = await _factory.SignedInClientAsync("bob@neurail.test");

        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync("Nowhere", "photos/101.jpg")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync("api/v1/store-files?store=HR&path=photos/101.jpg", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("api/v1/store-files", Ct)).StatusCode);
    }

    private Task<HttpResponseMessage> GetAsync(string store, string path) =>
        _client.GetAsync(NeuRailApi.StoreFileUri(store, path), Ct);

    private async Task StoreAsync(string name, Sensitivity sensitivity)
    {
        var store = await _client.PostAsJsonAsync(
            "api/v1/document-stores", new DocumentStoreInputDto(name, null, DocumentStoreKind.Local, "Documents", "HR", true, false, [".jpg", ".html", ".csv", ".db"], sensitivity), Ct);
        Assert.True(store.StatusCode == HttpStatusCode.Created, await store.Content.ReadAsStringAsync(Ct));
    }

    private async Task<List<string?>> AuditAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().AuditEvents.IgnoreQueryFilters()
            .Where(entry => entry.Type == AuditEventTypes.DocumentStoreFileDownloaded).Select(entry => entry.Subject).ToListAsync(Ct);
    }
}
