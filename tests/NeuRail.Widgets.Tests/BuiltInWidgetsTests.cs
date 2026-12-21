using NeuRail.Core.Catalog;
using NeuRail.Core.Serialization;
using NeuRail.Widgets.Inputs;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Tests;

/// <summary>The built-in catalog matches the table in <c>docs/WIDGET_GUIDE.md</c> §11.</summary>
public sealed class BuiltInWidgetsTests
{
    [Fact]
    public void Catalog_WidgetsAssembly_HasTheBuiltInWidgets()
    {
        var catalog = WidgetCatalog.FromAssemblies([typeof(TextInputWidget).Assembly]);

        Assert.Equal(
            [
                ("flowchemy.audio-narration", "Audio Narration", "Media"),
                ("flowchemy.brief", "Brief", "Prompts"),
                ("flowchemy.calculate", "Calculate", "Numbers"),
                ("flowchemy.chart", "Chart", "Outputs"),
                ("flowchemy.chat", "Chat", "Models"),
                ("flowchemy.data-map", "Data Map", "Data"),
                ("flowchemy.data-source", "Data Source", "Loaders"),
                ("flowchemy.data-table", "Data Table", "Data"),
                ("flowchemy.document-loader", "Document Loader", "Loaders"),
                ("flowchemy.document-writer", "Document Writer", "Outputs"),
                ("flowchemy.doodle-video", "Doodle Video", "Media"),
                ("flowchemy.end", "End", "Flow"),
                ("flowchemy.extract", "Extract", "Data"),
                ("flowchemy.for-each", "For Each", "Flow"),
                ("flowchemy.http-request", "HTTP Request", "Tools"),
                ("flowchemy.if-else", "If / Else", "Flow"),
                ("flowchemy.llm-chat", "LLM Chat", "Models"),
                ("flowchemy.presentation", "Presentation", "Media"),
                ("flowchemy.prompt-template", "Prompt Template", "Prompts"),
                ("flowchemy.repeat-until", "Repeat Until", "Flow"),
                ("flowchemy.run-tool", "Run Tool", "Tools"),
                ("flowchemy.save-to-store", "Save to Store", "Outputs"),
                ("flowchemy.set-variable", "Set Variable", "Logic"),
                ("flowchemy.spreadsheet-writer", "Spreadsheet Writer", "Outputs"),
                ("flowchemy.start", "Start", "Flow"),
                ("flowchemy.text-input", "Text Input", "Inputs"),
                ("flowchemy.text-output", "Text Output", "Outputs"),
            ],
            catalog.Descriptors.Select(descriptor => (descriptor.TypeId, descriptor.Name, descriptor.Category)).OrderBy(widget => widget.TypeId, StringComparer.Ordinal));
        var migrations = new ServiceCollection().AddNeuRailWidgets(typeof(TextInputWidget).Assembly).BuildServiceProvider().GetServices<IWidgetMigration>().ToList();
        Assert.All(catalog.Descriptors, descriptor =>
        {
            // A widget past version 1 upgrades from every earlier version (DEC-099).
            Assert.Equal(
                Enumerable.Range(1, descriptor.Version - 1),
                migrations.Where(migration => migration.WidgetType == descriptor.TypeId).Select(migration => migration.FromVersion).Order());
            Assert.False(string.IsNullOrWhiteSpace(descriptor.Icon));
            Assert.False(string.IsNullOrWhiteSpace(descriptor.Description));
        });
        Assert.Equal(
            ["flowchemy.audio-narration", "flowchemy.document-writer", "flowchemy.doodle-video", "flowchemy.presentation", "flowchemy.spreadsheet-writer"],
            catalog.Descriptors.Where(descriptor => descriptor.Version == 2).Select(descriptor => descriptor.TypeId).Order(StringComparer.Ordinal));
    }
}
