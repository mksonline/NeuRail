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
        var catalog = WidgetCatalog.FromAssemblies([typeof(VariablesWidget).Assembly]);

        Assert.Equal(
            [
                ("flowchemy.agent", "Agent", "Think"),
                ("flowchemy.audio-narration", "Audio", "Shape"),
                ("flowchemy.brief", "Brief", "Think"),
                ("flowchemy.calculate", "Calculate", "Gather"),
                ("flowchemy.chart", "Chart", "Shape"),
                ("flowchemy.chat", "Conversation", "Shape"),
                ("flowchemy.data-map", "Data Map", "Gather"),
                ("flowchemy.data-source", "Data Source", "Gather"),
                ("flowchemy.data-table", "Data Table", "Gather"),
                ("flowchemy.document-writer", "Document", "Shape"),
                ("flowchemy.doodle-video", "Video", "Shape"),
                ("flowchemy.extract", "Data", "Shape"),
                ("flowchemy.for-each", "For Each", "Steer"),
                ("flowchemy.http-request", "HTTP Request", "Steer"),
                ("flowchemy.hub", "Hub", "Think"),
                ("flowchemy.if-else", "If / Else", "Steer"),
                ("flowchemy.lead-agent", "Lead Agent", "Think"),
                ("flowchemy.presentation", "Presentation", "Shape"),
                ("flowchemy.repeat-until", "Repeat Until", "Steer"),
                ("flowchemy.run-tool", "Run Tool", "Steer"),
                ("flowchemy.save-to-store", "Save to Store", "Shape"),
                ("flowchemy.set-variable", "Set Variable", "Steer"),
                ("flowchemy.spreadsheet-writer", "Spreadsheet", "Shape"),
                ("flowchemy.start", "Variables", "Gather"),
                ("flowchemy.table", "Table", "Shape"),
            ],
            catalog.Descriptors.Select(descriptor => (descriptor.TypeId, descriptor.Name, descriptor.Category)).OrderBy(widget => widget.TypeId, StringComparer.Ordinal));
        var migrations = new ServiceCollection().AddNeuRailWidgets(typeof(VariablesWidget).Assembly).BuildServiceProvider().GetServices<IWidgetMigration>().ToList();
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
            [
                "flowchemy.agent", "flowchemy.brief", "flowchemy.document-writer", "flowchemy.doodle-video", "flowchemy.lead-agent",
                "flowchemy.repeat-until", "flowchemy.spreadsheet-writer", "flowchemy.start",
            ],
            catalog.Descriptors.Where(descriptor => descriptor.Version == 2).Select(descriptor => descriptor.TypeId).Order(StringComparer.Ordinal));

        // The two that named an assistant for their notes and scripts name an agent since version 3 (DEC-172), Chat is
        // the Conversation since its version 3 (DEC-173), and Extract is Data since its version 3 (DEC-174).
        Assert.Equal(
            ["flowchemy.audio-narration", "flowchemy.chat", "flowchemy.extract", "flowchemy.presentation"],
            catalog.Descriptors.Where(descriptor => descriptor.Version == 3).Select(descriptor => descriptor.TypeId).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Catalog_WidgetsAssembly_HasItsSearchMetadata()
    {
        // R4.18–R4.20: the snapshot of every built-in widget's category order, audience and keywords. Keywords are
        // true ones: Data Table claims Excel since it reads its sheets (M18), and "sql" is the start of two of its words.
        var catalog = WidgetCatalog.FromAssemblies([typeof(VariablesWidget).Assembly]);

        Assert.Equal(
            [
                ("flowchemy.agent", 1, "everyone", "ai, llm, model, assistant, role, persona, worker, tools"),
                ("flowchemy.audio-narration", 2, "everyone", "mp3, voice, speech, tts, narrate, chapters, audio narration"),
                ("flowchemy.brief", 1, "everyone", "prompt, prompt template, instructions, template, placeholders, versions, audience, tone"),
                ("flowchemy.calculate", 0, "everyone", "formula, join, group, sum, aggregate, lookup"),
                ("flowchemy.chart", 2, "everyone", "graph, plot, line, bar, pie, scatter, visualize"),
                ("flowchemy.chat", 2, "everyone", "ai, llm, chat, rag, question, answer, citations, ask"),
                ("flowchemy.data-map", 0, "everyone", "ontology, schema, relationships, entities, meaning"),
                ("flowchemy.data-source", 0, "everyone", "files, document loader, pdf, upload, knowledge, store, rag, search"),
                ("flowchemy.data-table", 0, "everyone", "database, query, csv, excel, xlsx, sqlite, sql server, rows"),
                ("flowchemy.document-writer", 2, "everyone", "word, docx, pdf, markdown, report, export, document writer"),
                ("flowchemy.doodle-video", 2, "everyone", "whiteboard, animation, captions, voice, doodle video"),
                ("flowchemy.extract", 2, "everyone", "ai, llm, fields, parse, structured, json, xml, extract"),
                ("flowchemy.for-each", 3, "everyone", "loop, iterate, repeat, list, items, frame"),
                ("flowchemy.http-request", 3, "everyone", "api, rest, web, url, fetch, call"),
                ("flowchemy.hub", 1, "everyone", "ai, llm, agent, prompt, knowledge, tables, answer, rag"),
                ("flowchemy.if-else", 3, "everyone", "condition, branch, decision, switch"),
                ("flowchemy.lead-agent", 1, "everyone", "ai, llm, agent, team, helpers, delegate, supervisor, multi-agent"),
                ("flowchemy.presentation", 2, "everyone", "powerpoint, pptx, slides, deck, storyboard"),
                ("flowchemy.repeat-until", 3, "everyone", "loop, retry, iterate, while, frame, judge"),
                ("flowchemy.run-tool", 3, "everyone", "script, powershell, python, command, code, execute"),
                ("flowchemy.save-to-store", 2, "everyone", "save, deliver, file, write, document store"),
                ("flowchemy.set-variable", 3, "everyone", "assign, expression, var, value"),
                ("flowchemy.spreadsheet-writer", 2, "everyone", "excel, xlsx, csv, workbook, sheet, export, spreadsheet writer"),
                ("flowchemy.start", 0, "everyone", "start, run inputs, text input, fixed text, constant, note, parameters, form"),
                ("flowchemy.table", 2, "everyone", "rows, columns, grid, list, ai, structured, json, markdown"),
            ],
            catalog.Descriptors
                .OrderBy(descriptor => descriptor.TypeId, StringComparer.Ordinal)
                .Select(descriptor => (descriptor.TypeId, descriptor.CategoryOrder, descriptor.Audience.ToString().ToLowerInvariant(), string.Join(", ", descriptor.Keywords))));
        Assert.All(catalog.Descriptors, descriptor =>
        {
            Assert.InRange(descriptor.Keywords.Count, 3, 8);

            // Every built-in category has its place in Core's order; a new one is added there.
            Assert.InRange(descriptor.CategoryOrder, 0, NeuRail.Core.Descriptors.WidgetCategories.Ordered.Count - 1);
            Assert.DoesNotContain(descriptor.Keywords, keyword => descriptor.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase) && keyword.Length == descriptor.Name.Length);
        });
        Assert.Contains("excel", catalog.Descriptors.Single(descriptor => descriptor.TypeId == "flowchemy.data-table").Keywords);
        Assert.Equal("Gather", catalog.Descriptors.OrderBy(descriptor => descriptor.CategoryOrder).First().Category);
    }
}
