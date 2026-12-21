using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using NeuRail.Core.Runs;
using NeuRail.Core.Serialization;
using NeuRail.Core.Validation;
using NeuRail.TestKit.Media;
using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Tests.Api;

/// <summary>
/// Iteration 3 demo through the real app with the steering example (M13.1a part): Presentation reads the storyboard and
/// both workbooks from a store folder, resolves each slide's table and shows its guesses as warnings, and Save to Store
/// puts the deck and its handout in the store (DEC-099); a misspelled
/// column and OPEN ITEMS stop the run.
/// </summary>
public sealed class PresentationDemoApiTests : IAsyncLifetime
{
    private readonly NeuRailAppFactory _factory = new() { ImportBytes = 64 * 1024 };
    private HttpClient _client = null!;
    private Guid _projectId;
    private Guid _steeringId;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _client = await _factory.SignedInClientAsync("ada@neurail.test");
        var folder = Path.Join(_factory.DocumentsDirectory, "Steering", "Q3");
        Directory.CreateDirectory(folder);
        Directory.CreateDirectory(Path.Join(_factory.DocumentsDirectory, "Steering", "Decks")); // Save to Store's Path is from the store's root; stores never make folders
        foreach (var (name, bytes) in SteeringFixture.Files())
        {
            await File.WriteAllBytesAsync(Path.Join(folder, name), bytes, Ct);
        }

        var response = await _client.PostAsJsonAsync("api/v1/document-stores", new DocumentStoreInputDto("Steering", null, DocumentStoreKind.Local, "Documents", "Steering", true, true, [".txt", ".xlsx", ".pptx", ".pdf", ".png", ".jpg"]), Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        _steeringId = (await response.Content.ReadFromJsonAsync<DocumentStoreDto>(Ct))!.Id;
    }

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task Run_SteeringStoryboard_ResolvesTheSlideTablesWithWarnings()
    {
        var started = TimeProvider.System.GetTimestamp();

        var events = await RunAsync("storyboard.txt");

        Assert.Empty(events.OfType<WidgetFailed>());
        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
        var issues = events.OfType<IssueRaised>().Select(raised => raised.Issue).ToList();
        Assert.Contains(issues, issue => issue.Code == IssueCodes.ColumnFuzzy && issue.Message.Contains("used \"Region Name\" for \"Region\"", StringComparison.Ordinal));
        Assert.Contains(issues, issue => issue.Code == IssueCodes.TotalsExcluded && issue.Message.Contains("Grand total", StringComparison.Ordinal));
        Assert.DoesNotContain(issues, issue => issue.Severity == IssueSeverity.Error);
        var summary = Assert.Single(events.OfType<ResultPublished>(), published => published.WidgetId == "deck");
        Assert.Equal("steering-q3.pptx (10 slides)", summary.Title);
        Assert.Equal("Decks/steering-q3.pptx, Decks/steering-q3.handout.pdf", Assert.Single(events.OfType<ResultPublished>(), published => published.WidgetId == "save").Title);
        var folder = Path.Join(_factory.DocumentsDirectory, "Steering", "Decks");
        Assert.Equal(["steering-q3.handout.pdf", "steering-q3.pptx"], Directory.GetFileSystemEntries(folder).Select(Path.GetFileName).Order()); // the package is kept as artifacts (DEC-088)
        Assert.StartsWith("%PDF", await File.ReadAllTextAsync(Path.Join(folder, "steering-q3.handout.pdf"), Ct), StringComparison.Ordinal);
        using (var deck = PresentationDocument.Open(Path.Join(folder, "steering-q3.pptx"), false))
        {
            Assert.Empty(new OpenXmlValidator().Validate(deck, Ct).Select(error => $"{error.Part?.Uri} {error.Path?.XPath}: {error.Description}"));
            Assert.Equal(10, deck.PresentationPart!.SlideParts.Count());
            Assert.All(deck.PresentationPart.SlideParts, slide => Assert.NotNull(slide.NotesSlidePart));
            Assert.True(deck.PresentationPart.SlideParts.Sum(slide => slide.ChartParts.Count()) >= 3);
        }

        var text = ((JsonElement)summary.Value!).GetString()!;
        Assert.Equal(10, text.Split("\n## ").Length - 1);
        Assert.Contains(issues, issue => issue.Code == IssueCodes.DiagramNotRead); // Redraw pictures kept as pictures until M13.1c
        TestContext.Current.SendDiagnosticMessage($"Presentation M13.1b demo run: {TimeProvider.System.GetElapsedTime(started).TotalMilliseconds:F0} ms");
    }

    [Fact]
    public async Task Run_MisspelledColumn_StopsListingTheRealHeaders()
    {
        await WriteStoryboardAsync("wrong.txt", SteeringFixture.Storyboard.Replace("Revenue › Actual, Revenue › Target", "Revenue › Actul, Revenue › Target", StringComparison.Ordinal));

        var events = await RunAsync("wrong.txt");

        var failed = Assert.Single(events.OfType<WidgetFailed>());
        Assert.Contains("no column \"Revenue › Actul\"", failed.Message, StringComparison.Ordinal);
        Assert.Contains("Columns found: Quarter, Region Name, Channel, Orders, Revenue › Actual, Revenue › Target, Margin %", failed.Message, StringComparison.Ordinal);
        Assert.Contains("Did you mean \"Revenue › Actual\"?", failed.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_OpenItems_StopsTheRun()
    {
        await WriteStoryboardAsync("open.txt", SteeringFixture.Storyboard + "\nOPEN ITEMS\n- Confirm the Q4 forecast with finance\n");

        var events = await RunAsync("open.txt");

        Assert.Contains("OPEN ITEMS", Assert.Single(events.OfType<WidgetFailed>()).Message, StringComparison.Ordinal);
        Assert.Contains(events.OfType<IssueRaised>(), raised => raised.Issue.Code == IssueCodes.StoryboardOpenItems);
    }

    [Fact]
    public async Task Run_InternalStoreIntoAPublicStore_StopsAtSaveWithFch5015()
    {
        Directory.CreateDirectory(Path.Join(_factory.DocumentsDirectory, "Shared", "Decks"));
        var created = await _client.PostAsJsonAsync("api/v1/document-stores", new DocumentStoreInputDto("Shared", null, DocumentStoreKind.Local, "Documents", "Shared", true, true, [".pptx", ".pdf"], Core.Data.Sensitivity.Public), Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var events = await RunAsync("storyboard.txt", "Shared");

        Assert.Contains(events.OfType<IssueRaised>(), raised => raised.Issue.Code == IssueCodes.FileAboveStoreLabel);
        Assert.Equal("save", Assert.Single(events.OfType<WidgetFailed>()).WidgetId);
        Assert.Empty(Directory.GetFileSystemEntries(Path.Join(_factory.DocumentsDirectory, "Shared", "Decks")));
        Assert.All(await FilesAsync(), item => Assert.Equal("Internal", item.Sensitivity));
    }

    [Fact]
    public async Task Run_ConfidentialStore_LabelsTheDeckFilesConfidential()
    {
        await RelabelAsync("Steering", Core.Data.Sensitivity.Confidential);

        var events = await RunAsync("storyboard.txt");

        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
        Assert.All(await FilesAsync(), item => Assert.Equal("Confidential", item.Sensitivity));
    }

    private async Task<IReadOnlyList<ArtifactDto>> FilesAsync()
    {
        var listing = (await _client.GetFromJsonAsync<ArtifactListDto>($"api/v1/projects/{_projectId}/artifacts?folder=files", Ct))!;
        Assert.Equal(2, listing.Items.Count); // the deck and its handout
        return listing.Items;
    }

    private async Task RelabelAsync(string name, Core.Data.Sensitivity sensitivity)
    {
        var response = await _client.PutAsJsonAsync($"api/v1/document-stores/{_steeringId}", new DocumentStoreInputDto(name, null, DocumentStoreKind.Local, "Documents", name, true, true, [".txt", ".xlsx", ".pptx", ".pdf", ".png", ".jpg"], sensitivity), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private Task WriteStoryboardAsync(string name, string text) =>
        File.WriteAllTextAsync(Path.Join(_factory.DocumentsDirectory, "Steering", "Q3", name), text, Ct);

    private async Task<List<RunEvent>> RunAsync(string storyboard, string saveStore = "Steering")
    {
        var projectId = _projectId = await NeuRailAppFactory.CreateProjectAsync(_client, "Steering deck");
        var workflow = ProjectSerializer.Read($$"""
            {
              "format": "flowchemy.project",
              "formatVersion": 1,
              "name": "Demo",
              "workflows": [ { "id": "main", "name": "Main", "widgets": [
                { "id": "deck", "type": "flowchemy.presentation", "version": 2, "position": { "x": 0, "y": 0 }, "properties": {
                    "store": "$store:Steering", "folder": "Q3", "storyboard": "{{storyboard}}", "fileName": "steering-q3" } },
                { "id": "save", "type": "flowchemy.save-to-store", "version": 1, "position": { "x": 320, "y": 0 }, "properties": {
                    "store": "$store:{{saveStore}}", "path": "Decks" } }
              ], "links": [ { "from": "deck.deckFile", "to": "save.files" }, { "from": "deck.handoutFile", "to": "save.files" } ] } ]
            }
            """).Project!.Workflows[0];
        var response = await _client.PostAsJsonAsync($"api/v1/projects/{projectId}/workflows/main/runs", new RunRequestDto(workflow), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(Ct));
        var events = new List<RunEvent>();
        await foreach (var data in ServerSentEvents.ReadAsync(reader, Ct))
        {
            events.Add(JsonSerializer.Deserialize<RunEvent>(data, JsonSerializerOptions.Web)!);
        }

        return events;
    }
}
