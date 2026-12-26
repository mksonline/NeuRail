using System.Text.Json.Nodes;
using NeuRail.Core.Catalog;
using NeuRail.Core.Model;
using NeuRail.Core.Serialization;
using NeuRail.Core.Validation;
using NeuRail.TestKit;
using NeuRail.Widgets.Inputs;
using NeuRail.Widgets.Shared;
using NeuRail.Widgets.Stores;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Tests.Shared;

/// <summary>
/// The version 1 file widgets, which saved to a store, open as version 2 with a Save to Store beside each (DEC-099): the
/// same store, place and If the file exists, the old Path links moved, and a second read changes nothing.
/// </summary>
public sealed class StoreOutputMigrationTests
{
    private static readonly IReadOnlyList<IWidgetMigration> Migrations =
        [.. new ServiceCollection().AddNeuRailWidgets(typeof(VariablesWidget).Assembly).BuildServiceProvider().GetServices<IWidgetMigration>()];

    private static ProjectReadOptions Options => new() { Migrations = Migrations };

    [Fact]
    public void Read_V1Fixture_UpgradesEveryFileWidgetWithASaveToStore()
    {
        var read = ProjectSerializer.Read(Fixtures.Read(Fixtures.StoreOutputsV1), Options);

        var workflow = Assert.Single(read.Project!.Workflows);
        Assert.Equal(8, read.Issues.Count(issue => issue.Code == IssueCodes.WidgetMigrated && issue.Severity == IssueSeverity.Info)); // And its two Text Outputs went (R9.5), its Text Input is Variables (R9.12).
        Assert.DoesNotContain(read.Issues, issue => issue.Severity == IssueSeverity.Error);
        Assert.Equal(1, Node(workflow, "save").Version); // Save to Store only gained an input

        var deck = Node(workflow, "deck");
        Assert.Equal(3, deck.Version); // 2 took its file out; 3 names an agent where it named an assistant (DEC-172)
        Assert.Equal(("$store:Steering", "steering-q3.pptx"), (Text(deck, "store"), Text(deck, "fileName")));
        Assert.Null(deck.Properties!["saveAs"]);
        Assert.Null(deck.Properties!["ifExists"]);
        var deckSave = Node(workflow, "deck-save");
        Assert.Equal((SaveToStoreWidget.TypeId, "Save Steering deck", new Position(620, 0)), (deckSave.Type, deckSave.Label, deckSave.Position));
        Assert.Equal(("$store:Steering", "Decks/steering-q3.pptx", "stop"), (Text(deckSave, "store"), Text(deckSave, "path"), Text(deckSave, "ifExists")));

        Assert.Equal(("$store:Steering", "Decks"), (Text(Node(workflow, "video-save"), "store"), Text(Node(workflow, "video-save"), "path")));
        Assert.Null(Node(workflow, "video").Properties!["fileName"]);
        Assert.Equal(("$store:Steering", "Audio/steering-q3.narration.mp3"), (Text(Node(workflow, "narration-save"), "store"), Text(Node(workflow, "narration-save"), "path")));

        var report = Node(workflow, "report");
        Assert.Null(report.Properties!["store"]);
        Assert.Equal("renewal-risks", Text(report, "fileName"));
        Assert.Equal(("$store:Reports", "reports"), (Text(Node(workflow, "report-save"), "store"), Text(Node(workflow, "report-save"), "path")));

        var sheet = Node(workflow, "sheet");
        Assert.Equal((null, null, "summary.xlsx"), (sheet.Properties!["store"], sheet.Properties["path"], Text(sheet, "fileName")));
        Assert.Equal("tables/summary.xlsx", Text(Node(workflow, "sheet-save"), "path"));

        var links = workflow.Links.Select(link => $"{link.From}>{link.To}").ToList();
        Assert.Equal(["savedPath"], deckSave.Result!.Outputs!.Keys);
        Assert.Equal(["captionsFile"], Node(workflow, "video").Result!.Outputs!.Keys);
        Assert.Equal(
            ["deck.deckFile", "deck.handoutFile"],
            workflow.Links.Where(link => link.To == "deck-save.files").Select(link => link.From));
        Assert.Equal(
            ["video.video", "video.captionsFile", "video.renderPlan"],
            workflow.Links.Where(link => link.To == "video-save.files").Select(link => link.From));
        Assert.DoesNotContain(links, link => link.StartsWith("deck.savedPath", StringComparison.Ordinal));
    }

    [Fact]
    public void Read_UpgradedProjectAgain_ChangesNothing()
    {
        var first = ProjectSerializer.Read(Fixtures.Read(Fixtures.StoreOutputsV1), Options);
        var text = ProjectSerializer.Write(first.Project!);

        var second = ProjectSerializer.Read(text, Options);

        Assert.DoesNotContain(second.Issues, issue => issue.Code == IssueCodes.WidgetMigrated);
        Assert.Equal(text, ProjectSerializer.Write(second.Project!));
    }

    [Fact]
    public void Read_WithoutMigrations_KeepsVersionOne()
    {
        var read = ProjectSerializer.Read(Fixtures.Read(Fixtures.StoreOutputsV1));

        Assert.Equal(1, Node(read.Project!.Workflows[0], "deck").Version);
        Assert.DoesNotContain(read.Issues, issue => issue.Code == IssueCodes.WidgetMigrated);
    }

    [Fact]
    public void Read_SingleWorkflowFile_UpgradesItToo()
    {
        var workflow = ProjectSerializer.Read(Fixtures.Read(Fixtures.StoreOutputsV1)).Project!.Workflows[0];

        var read = WorkflowSerializer.Read(WorkflowSerializer.Write(workflow), Options);

        Assert.Equal(2, Node(read.Workflow!, "report").Version);
        Assert.Contains(read.Issues, issue => issue.Code == IssueCodes.WidgetMigrated && issue.Path == "widgets[4]");
    }

    [Fact]
    public void Migrate_NoStore_AddsNoSaveToStoreAndDropsThePathLinks()
    {
        var workflow = Workflow(
            Widget("report", "flowchemy.document-writer", new JsonObject { ["saveAs"] = "r" }),
            [new Link("report.savedPath", "out.text")]);

        var result = new DocumentWriterStoreOutputMigration().Migrate(workflow, workflow.Widgets[0]);

        Assert.Single(result.Workflow.Widgets);
        Assert.Empty(result.Workflow.Links);
        Assert.Equal("r", Text(result.Workflow.Widgets[0], "fileName"));
        Assert.Contains("its links were removed", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Migrate_NoStoreAndNoLinks_SaysToAddASaveToStore()
    {
        var workflow = Workflow(Widget("sheet", "flowchemy.spreadsheet-writer", null), []);

        var result = new SpreadsheetWriterStoreOutputMigration().Migrate(workflow, workflow.Widgets[0]);

        Assert.Single(result.Workflow.Widgets);
        Assert.Contains("Add a Save to Store", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Migrate_IdTaken_NumbersTheSaveToStore()
    {
        var workflow = Workflow(
            Widget("report", "flowchemy.document-writer", new JsonObject { ["store"] = "$store:Reports", ["saveAs"] = "renewal.docx" }),
            [],
            Widget("report-save", "flowchemy.text-output", null));

        var result = new DocumentWriterStoreOutputMigration().Migrate(workflow, workflow.Widgets[0]);

        var added = Assert.Single(result.Workflow.Widgets, node => node.Type == SaveToStoreWidget.TypeId);
        Assert.Equal(("report-save-2", string.Empty, null), (added.Id, Text(added, "path"), added.Label));
        Assert.Null(added.Properties!["ifExists"]);
    }

    [Fact]
    public void Migrate_SaveAsAFolder_KeepsTheFolder()
    {
        var workflow = Workflow(Widget("v", "flowchemy.doodle-video", new JsonObject { ["store"] = "$store:S", ["saveAs"] = "Videos/" }), []);

        var result = new DoodleVideoStoreOutputMigration().Migrate(workflow, workflow.Widgets[0]);

        Assert.Equal("Videos", Text(result.Workflow.Widgets[1], "path"));
        Assert.Null(result.Workflow.Widgets[0].Properties!["fileName"]);
    }

    [Fact]
    public void Migrate_DeckFromAVersionOnePresentation_UsesItsStoreAndFolder()
    {
        var workflow = Workflow(
            Widget("p", "flowchemy.presentation", new JsonObject { ["store"] = "$store:S", ["saveAs"] = "Decks/q3.pptx" }),
            [new Link("p.deck", "n.deck")],
            Widget("n", "flowchemy.audio-narration", null));

        var result = new AudioNarrationStoreOutputMigration().Migrate(workflow, workflow.Widgets[1]);

        Assert.Equal(("$store:S", "Decks"), (Text(result.Workflow.Widgets[2], "store"), Text(result.Workflow.Widgets[2], "path")));
    }

    [Theory]
    [InlineData("flowchemy.text-input", null)]
    [InlineData("flowchemy.presentation", "{}")]
    public void Migrate_DeckFromElsewhereOrUnsaved_AddsNoSaveToStore(string producer, string? properties)
    {
        var workflow = Workflow(
            Widget("p", producer, properties is null ? null : JsonNode.Parse(properties)!.AsObject()) with { Version = 2 },
            [new Link("p.deck", "n.deck")],
            Widget("n", "flowchemy.audio-narration", null));

        var result = new AudioNarrationStoreOutputMigration().Migrate(workflow, workflow.Widgets[1]);

        Assert.Equal(2, result.Workflow.Widgets.Count);
    }

    private static WidgetNode Node(WorkflowDocument workflow, string id) => Assert.Single(workflow.Widgets, node => node.Id == id);

    private static string? Text(WidgetNode node, string property) => node.Properties?[property]?.GetValue<string>();

    private static WidgetNode Widget(string id, string type, JsonObject? properties) =>
        new() { Id = id, Type = type, Version = 1, Position = new Position(0, 0), Properties = properties };

    private static WorkflowDocument Workflow(WidgetNode first, IReadOnlyList<Link> links, params WidgetNode[] more) =>
        new() { Id = "main", Name = "Main", Widgets = [first, .. more], Links = links };
}
