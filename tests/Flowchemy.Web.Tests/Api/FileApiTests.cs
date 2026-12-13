using System.Net;
using System.Net.Http.Json;
using Flowchemy.Infrastructure.Data;
using Flowchemy.Web.Api;
using Flowchemy.Web.Client.Api;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace Flowchemy.Web.Tests.Api;

/// <summary>The file endpoints (R1.15): readable types only, within the size limit, listed and deleted per project.</summary>
public sealed class FileApiTests : IAsyncLifetime
{
    private readonly FlowchemyAppFactory _factory = new();
    private HttpClient _client = null!;
    private Guid _projectId;

    public async ValueTask InitializeAsync()
    {
        _client = await _factory.SignedInClientAsync("ada@flowchemy.test");
        _projectId = await FlowchemyAppFactory.CreateProjectAsync(_client, "Docs");
    }

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    /// <summary>A multipart body with one file, as the browser sends it.</summary>
    /// <param name="fileName">The file name.</param>
    /// <param name="bytes">The content.</param>
    /// <returns>The body.</returns>
    public static MultipartFormDataContent Upload(string fileName, byte[] bytes) => new() { { new ByteArrayContent(bytes), "file", fileName } };

    [Fact]
    public async Task Upload_Markdown_IsStoredListedAndDeletable()
    {
        var ct = TestContext.Current.CancellationToken;

        var response = await _client.PostAsync($"api/v1/projects/{_projectId}/files", Upload("../../notes.md", "# Hello"u8.ToArray()), ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var file = (await response.Content.ReadFromJsonAsync<StoredFileDto>(ct))!;
        Assert.Equal("notes.md", file.FileName);
        Assert.Equal(7, file.Length);
        var listed = Assert.Single((await _client.GetFromJsonAsync<StoredFileDto[]>($"api/v1/projects/{_projectId}/files", ct))!);
        Assert.Equal(file.Id, listed.Id);

        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"api/v1/projects/{_projectId}/files/{file.Id}", ct)).StatusCode);
        Assert.Empty((await _client.GetFromJsonAsync<StoredFileDto[]>($"api/v1/projects/{_projectId}/files", ct))!);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.DeleteAsync($"api/v1/projects/{_projectId}/files/{file.Id}", ct)).StatusCode);
    }

    [Fact]
    public async Task Limits_AreTheServersUploadRules()
    {
        var limits = (await _client.GetFromJsonAsync<LimitsDto>("api/v1/limits", TestContext.Current.CancellationToken))!;

        Assert.Equal(_factory.UploadBytes, limits.UploadBytes);
        Assert.Equal([".csv", ".docx", ".md", ".pdf", ".pptx", ".tsv", ".txt", ".xlsx"], limits.UploadExtensions.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("C:\\Users\\ada\\notes.md")]
    [InlineData("folder/notes.md")]
    public async Task Upload_PathInTheName_KeepsTheLastSegmentOnEveryOs(string fileName)
    {
        var response = await _client.PostAsync($"api/v1/projects/{_projectId}/files", Upload(fileName, "hi"u8.ToArray()), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("notes.md", (await response.Content.ReadFromJsonAsync<StoredFileDto>(TestContext.Current.CancellationToken))!.FileName);
    }

    [Fact]
    public async Task Upload_ControlCharacterInTheName_Is400()
    {
        var response = await _client.PostAsync($"api/v1/projects/{_projectId}/files", Upload("no\u0001tes.md", "hi"u8.ToArray()), TestContext.Current.CancellationToken);

        await ProjectApiTests.AssertProblemAsync(response, "file");
    }

    [Theory]
    [InlineData("tool.exe")]
    [InlineData("page.html")]
    [InlineData("noextension")]
    public async Task Upload_UnreadableType_Is400(string fileName)
    {
        var response = await _client.PostAsync($"api/v1/projects/{_projectId}/files", Upload(fileName, "data"u8.ToArray()), TestContext.Current.CancellationToken);

        await ProjectApiTests.AssertProblemAsync(response, "file");
    }

    [Fact]
    public async Task Upload_Empty_Is400()
    {
        var response = await _client.PostAsync($"api/v1/projects/{_projectId}/files", Upload("empty.md", []), TestContext.Current.CancellationToken);

        await ProjectApiTests.AssertProblemAsync(response, "file");
    }

    [Fact]
    public async Task Upload_OverTheLimit_Is400()
    {
        var response = await _client.PostAsync(
            $"api/v1/projects/{_projectId}/files", Upload("big.txt", new byte[_factory.UploadBytes + 1]), TestContext.Current.CancellationToken);

        await ProjectApiTests.AssertProblemAsync(response, "file");
    }

    [Fact]
    public async Task Upload_WorkspaceFull_Is400AndStoresNothing()
    {
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var user = await scope.ServiceProvider.GetRequiredService<UserManager<FlowchemyUser>>().FindByEmailAsync("ada@flowchemy.test");
            var db = scope.ServiceProvider.GetRequiredService<FlowchemyDbContext>();
            for (var i = 0; i < FileEndpoints.MaxPerWorkspace; i++)
            {
                db.Files.Add(new StoredFile { Id = Guid.NewGuid(), WorkspaceId = user!.WorkspaceId, ProjectId = _projectId, FileName = $"f{i}.md", Length = 1 });
            }

            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var response = await _client.PostAsync($"api/v1/projects/{_projectId}/files", Upload("one-more.md", [1]), TestContext.Current.CancellationToken);

        await ProjectApiTests.AssertProblemAsync(response, "file");
        Assert.Contains("at most 1000 files", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
        var listed = await _client.GetFromJsonAsync<List<StoredFileDto>>($"api/v1/projects/{_projectId}/files", TestContext.Current.CancellationToken);
        Assert.Equal(FileEndpoints.MaxPerWorkspace, listed!.Count);
    }

    [Fact]
    public async Task Upload_NoFile_Is400()
    {
        using var content = new MultipartFormDataContent { { new StringContent("x"), "other" } };

        var response = await _client.PostAsync($"api/v1/projects/{_projectId}/files", content, TestContext.Current.CancellationToken);

        await ProjectApiTests.AssertProblemAsync(response, "file");
    }

    [Fact]
    public async Task Files_OfMissingProject_Are404()
    {
        var response = await _client.GetAsync($"api/v1/projects/{Guid.Empty}/files", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
