using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NeuRail.Core.Artifacts;
using NeuRail.Core.Data;
using NeuRail.Infrastructure.Artifacts;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Tests.Api;

/// <summary>
/// The Artifacts and Decisions views' endpoints (DEC-093): workspace-scoped lists, detail and previews that never run
/// in the page or show Confidential values, Pin, an audited Delete, and each widget's latest decisions.
/// </summary>
public sealed class ArtifactBrowseApiTests : IAsyncLifetime
{
    private readonly NeuRailAppFactory _factory = new();
    private HttpClient _client = default!;
    private Guid _projectId;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Base => $"api/v1/projects/{_projectId}";

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        _client = await _factory.SignedInClientAsync("ada@neurail.test");
        _projectId = await NeuRailAppFactory.CreateProjectAsync(_client, "Reports");
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task List_KeptArtifacts_AreListedWithCountsPerWidget()
    {
        var facts = await KeepAsync("extract", ArtifactDraft.Text(ArtifactFolder.Inferences, "acme", "facts", """{"rows":[]}""", "application/json"));
        await KeepAsync("chart", ArtifactDraft.Text(ArtifactFolder.Renders, "summary", "preview", "<svg/>", "image/svg+xml"));

        var listing = (await _client.GetFromJsonAsync<ArtifactListDto>($"{Base}/artifacts", Ct))!;
        var filtered = (await _client.GetFromJsonAsync<ArtifactListDto>($"{Base}/artifacts?widgetId=extract&folder=inferences", Ct))!;

        Assert.Equal(2, listing.Items.Count);
        Assert.Equal(new Dictionary<string, int> { ["extract"] = 1, ["chart"] = 1 }, listing.Counts);
        var item = Assert.Single(filtered.Items);
        Assert.Equal((facts.Id, "inferences", "facts", "acme", "extract", "main"), (item.Id, item.Folder, item.Kind, item.Subject, item.WidgetId, item.WorkflowId));
        Assert.StartsWith("reports/extract/facts/acme@", item.Name, StringComparison.Ordinal);
    }

    [Fact]
    public async Task List_BadQuery_Is400()
    {
        var folder = await _client.GetAsync($"{Base}/artifacts?folder=nonsense", Ct);
        var widget = await _client.GetAsync($"{Base}/artifacts?widgetId={new string('w', 65)}", Ct);
        var decisions = await _client.GetAsync($"{Base}/decisions?workflowId={new string('w', 65)}", Ct);

        Assert.Equal((HttpStatusCode.BadRequest, HttpStatusCode.BadRequest, HttpStatusCode.BadRequest), (folder.StatusCode, widget.StatusCode, decisions.StatusCode));
    }

    [Fact]
    public async Task Detail_KeptArtifact_GivesVersionsAndUses()
    {
        var facts = await KeepAsync("extract", ArtifactDraft.Text(ArtifactFolder.Inferences, "acme", "facts", """{"rows":[]}""", "application/json"));

        var detail = (await _client.GetFromJsonAsync<ArtifactDetailDto>($"{Base}/artifacts/{facts.Id}", Ct))!;

        Assert.Equal(facts.Id, detail.Artifact.Id);
        Assert.Equal(facts.Id, Assert.Single(detail.Versions).Id);
        Assert.Empty(detail.Uses);
    }

    [Fact]
    public async Task Content_Json_IsAnAttachmentThatIsNeverSniffed()
    {
        var facts = await KeepAsync("extract", ArtifactDraft.Text(ArtifactFolder.Inferences, "acme", "facts", """{"client":"Acme"}""", "application/json"));

        var response = await _client.GetAsync($"{Base}/artifacts/{facts.Id}/content", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("attachment", response.Content.Headers.ContentDisposition!.DispositionType);
        Assert.Equal("""{"client":"Acme"}""", await response.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task Content_Svg_IsServedAsBytesNeverAsAnImageThePageRuns()
    {
        var drawing = await KeepAsync("chart", ArtifactDraft.Text(ArtifactFolder.Renders, "summary", "preview", "<svg><script>alert(1)</script></svg>", "image/svg+xml"));

        var response = await _client.GetAsync($"{Base}/artifacts/{drawing.Id}/content", Ct);

        Assert.Equal("application/octet-stream", response.Content.Headers.ContentType!.MediaType);
    }

    [Fact]
    public async Task Content_Markdown_IsPlainText()
    {
        var notes = await KeepAsync("summarize", ArtifactDraft.Text(ArtifactFolder.Renders, "summary", "notes", "# Hi", "text/markdown"));

        var response = await _client.GetAsync($"{Base}/artifacts/{notes.Id}/content", Ct);

        Assert.Equal("text/plain", response.Content.Headers.ContentType!.MediaType);
    }

    [Fact]
    public async Task Content_ConfidentialJson_MasksEveryValue()
    {
        var facts = await KeepAsync("extract", ArtifactDraft.Text(ArtifactFolder.Inferences, "acme", "facts", """{"client":"Acme","rows":[{"salary":120000}]}""", "application/json") with { Sensitivity = Sensitivity.Confidential });

        var text = await _client.GetStringAsync($"{Base}/artifacts/{facts.Id}/content", Ct);

        Assert.DoesNotContain("Acme", text, StringComparison.Ordinal);
        Assert.DoesNotContain("120000", text, StringComparison.Ordinal);
        Assert.Contains("\"client\"", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Content_ConfidentialText_Is403()
    {
        var notes = await KeepAsync("summarize", ArtifactDraft.Text(ArtifactFolder.Renders, "summary", "notes", "salary 120000", "text/plain") with { Sensitivity = Sensitivity.Confidential });

        var response = await _client.GetAsync($"{Base}/artifacts/{notes.Id}/content", Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.DoesNotContain("120000", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Pin_ThenList_ShowsItPinned()
    {
        var facts = await KeepAsync("extract", ArtifactDraft.Text(ArtifactFolder.Inferences, "acme", "facts", "{}", "application/json"));

        var response = await _client.PostAsJsonAsync($"{Base}/artifacts/{facts.Id}/pin", new ArtifactPinDto(true), Ct);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.True(Assert.Single((await _client.GetFromJsonAsync<ArtifactListDto>($"{Base}/artifacts", Ct))!.Items).Pinned);
    }

    [Fact]
    public async Task Delete_KeptArtifact_GoesToTheTrashAndIsAudited()
    {
        var facts = await KeepAsync("extract", ArtifactDraft.Text(ArtifactFolder.Inferences, "acme", "facts", "{}", "application/json"));

        var response = await _client.DeleteAsync($"{Base}/artifacts/{facts.Id}", Ct);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty((await _client.GetFromJsonAsync<ArtifactListDto>($"{Base}/artifacts", Ct))!.Items);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.DeleteAsync($"{Base}/artifacts/{facts.Id}", Ct)).StatusCode);
        await using var scope = _factory.Services.CreateAsyncScope();
        var audit = await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().AuditEvents.IgnoreQueryFilters()
            .Where(row => row.Type == AuditEventTypes.ArtifactDeleted).Select(row => row.Subject).ToListAsync(Ct);
        Assert.StartsWith($"{_projectId:N} {Guid.Parse(facts.Id):N}", Assert.Single(audit), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Decisions_KeptInferences_AreListedPerWidget()
    {
        var kept = await KeepAsync("extract", Inferences.Draft("acme-md", [Guess()]));

        var decisions = (await _client.GetFromJsonAsync<DecisionsDto>($"{Base}/decisions", Ct))!;

        var widget = Assert.Single(decisions.Widgets);
        Assert.Equal("extract", widget.WidgetId);
        var decision = Assert.Single(widget.Decisions);
        Assert.Equal((kept.Id, false, "Acme Corp"), (decision.ArtifactId, decision.Masked, decision.Inference.Answer));
        Assert.Equal("line 2: Client: Acme Corp", Assert.Single(decision.Inference.Evidence).Text);
    }

    [Fact]
    public async Task Decisions_Confidential_AreMasked()
    {
        await KeepAsync("extract", Inferences.Draft("acme-md", [Guess()]) with { Sensitivity = Sensitivity.Confidential });

        var decision = Assert.Single(Assert.Single((await _client.GetFromJsonAsync<DecisionsDto>($"{Base}/decisions", Ct))!.Widgets).Decisions);

        Assert.True(decision.Masked);
        Assert.Equal("••••", decision.Inference.Answer);
        Assert.All(decision.Inference.Alternatives, alternative => Assert.Equal("••••", alternative.Value));
        Assert.Equal("••••", Assert.Single(decision.Inference.Evidence).Text);
    }

    [Fact]
    public async Task UnknownArtifact_Is404()
    {
        var unknown = Guid.NewGuid();

        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"{Base}/artifacts/{unknown}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"{Base}/artifacts/{unknown}/content", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"{Base}/artifacts/{unknown}/download", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.PostAsJsonAsync($"{Base}/artifacts/{unknown}/pin", new ArtifactPinDto(true), Ct)).StatusCode);
    }

    [Fact]
    public async Task Artifacts_OfAnotherWorkspace_Are404AndUntouched()
    {
        var facts = await KeepAsync("extract", ArtifactDraft.Text(ArtifactFolder.Inferences, "acme", "facts", "{}", "application/json"));
        await KeepAsync("extract", Inferences.Draft("acme-md", [Guess()]));
        var deck = await KeepAsync("deck", new ArtifactDraft(ArtifactFolder.Files, "q3", "deck", MediaTypes.Pptx, "PK"u8.ToArray()));
        var other = await _factory.SignedInClientAsync("bob@neurail.test");

        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"{Base}/artifacts", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"{Base}/artifacts/{facts.Id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"{Base}/artifacts/{facts.Id}/content", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"{Base}/artifacts/{deck.Id}/download", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsJsonAsync($"{Base}/artifacts/{facts.Id}/pin", new ArtifactPinDto(true), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync($"{Base}/artifacts/{facts.Id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"{Base}/decisions", Ct)).StatusCode);
        var mine = (await _client.GetFromJsonAsync<ArtifactListDto>($"{Base}/artifacts", Ct))!;
        Assert.Equal(3, mine.Items.Count);
        Assert.DoesNotContain(mine.Items, item => item.Pinned);
    }

    [Fact]
    public async Task Download_File_IsTheWholeFileAsAnAttachmentNamedForIt()
    {
        var content = new byte[3 * 1024 * 1024]; // past the 2 MB preview cap
        content[0] = 0x50;
        var deck = await KeepAsync("deck", new ArtifactDraft(ArtifactFolder.Files, "steering-q3", "deck", MediaTypes.Pptx, content));

        using var response = await _client.GetAsync($"{Base}/artifacts/{deck.Id}/download", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/octet-stream", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal(("attachment", "steering-q3.pptx"), (response.Content.Headers.ContentDisposition!.DispositionType, response.Content.Headers.ContentDisposition.FileNameStar ?? response.Content.Headers.ContentDisposition.FileName?.Trim('"')));
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal(content, await response.Content.ReadAsByteArrayAsync(Ct));
    }

    [Fact]
    public async Task Download_ConfidentialFile_IsAllowedAndAudited()
    {
        var deck = await KeepAsync("deck", new ArtifactDraft(ArtifactFolder.Files, "q3", "deck", MediaTypes.Pptx, "PK"u8.ToArray()) { Sensitivity = Sensitivity.Confidential });

        using var response = await _client.GetAsync($"{Base}/artifacts/{deck.Id}/download", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await using var scope = _factory.Services.CreateAsyncScope();
        var audit = await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().AuditEvents.IgnoreQueryFilters()
            .Where(row => row.Type == AuditEventTypes.FileDownloaded).Select(row => row.Subject).ToListAsync(Ct);
        Assert.Contains($"{_projectId:N} {Guid.Parse(deck.Id):N}: 2 Confidential", Assert.Single(audit), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Download_ArtifactOutsideFiles_Is404()
    {
        var facts = await KeepAsync("extract", ArtifactDraft.Text(ArtifactFolder.Inferences, "acme", "facts", "{}", "application/json"));
        var preview = await KeepAsync("chart", ArtifactDraft.Text(ArtifactFolder.Renders, "summary", "preview", "<svg/>", "image/svg+xml"));

        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"{Base}/artifacts/{facts.Id}/download", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"{Base}/artifacts/{preview.Id}/download", Ct)).StatusCode);
    }

    [Fact]
    public async Task Download_FileOfAnotherProject_Is404()
    {
        var deck = await KeepAsync("deck", new ArtifactDraft(ArtifactFolder.Files, "q3", "deck", MediaTypes.Pptx, "PK"u8.ToArray()));
        var otherProject = await NeuRailAppFactory.CreateProjectAsync(_client, "Other");

        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"api/v1/projects/{otherProject}/artifacts/{deck.Id}/download", Ct)).StatusCode);
    }

    private static Inference Guess() => new("acme-md.client", "value", "What is the client in acme.md?", "Acme Corp", "model:default")
    {
        Confidence = 0.9,
        Anchor = ArtifactHash.OfText("acme"),
        Alternatives = [new InferenceAlternative("Acme", 0.4)],
        Evidence = [new InferenceEvidence("acme.md › line 2", "line 2: Client: Acme Corp")],
    };

    private async Task<Guid> WorkspaceAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().Projects.IgnoreQueryFilters()
            .Where(project => project.Id == _projectId).Select(project => project.WorkspaceId).SingleAsync(Ct);
    }

    private async Task<ArtifactRef> KeepAsync(string nodeId, ArtifactDraft draft)
    {
        var store = _factory.Services.GetRequiredService<FileArtifactStore>();
        var at = new ArtifactLocation(await WorkspaceAsync(), _projectId, "Reports", "main", nodeId, nodeId, "flowchemy." + nodeId, 1, ArtifactHash.OfText(nodeId));
        return (await store.PutAsync(at, draft, null, Ct))!;
    }
}
