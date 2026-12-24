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
                ("flowchemy.agent", "Agent", "Models"),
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
                ("flowchemy.lead-agent", "Lead Agent", "Models"),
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

    [Fact]
    public void Catalog_WidgetsAssembly_HasItsSearchMetadata()
    {
        // R4.18–R4.20: the snapshot of every built-in widget's category order, audience and keywords. Keywords are
        // true ones: Data Table claims Excel since it reads its sheets (M18), and "sql" is the start of two of its words.
        var catalog = WidgetCatalog.FromAssemblies([typeof(TextInputWidget).Assembly]);

        Assert.Equal(
            [
                ("flowchemy.agent", 5, "everyone", "ai, llm, model, tools, assistant, automate, function calling, research"),
                ("flowchemy.audio-narration", 10, "everyone", "mp3, voice, speech, tts, audio, narrate, chapters"),
                ("flowchemy.brief", 4, "everyone", "prompt, instructions, template, placeholders, versions"),
                ("flowchemy.calculate", 6, "everyone", "formula, join, group, sum, aggregate, lookup"),
                ("flowchemy.chart", 9, "everyone", "graph, plot, line, bar, pie, scatter, visualize"),
                ("flowchemy.chat", 5, "everyone", "ai, llm, rag, question, answer, citations, knowledge"),
                ("flowchemy.data-map", 3, "everyone", "ontology, schema, relationships, entities, meaning"),
                ("flowchemy.data-source", 2, "everyone", "files, documents, knowledge, store, rag, search"),
                ("flowchemy.data-table", 3, "everyone", "database, query, csv, excel, xlsx, sqlite, sql server, rows"),
                ("flowchemy.document-loader", 2, "expert", "file, pdf, upload, ocr, read, folder"),
                ("flowchemy.document-writer", 9, "everyone", "word, docx, pdf, markdown, report, export"),
                ("flowchemy.doodle-video", 10, "everyone", "whiteboard, animation, video, captions, voice"),
                ("flowchemy.end", 0, "everyone", "finish, result, stop"),
                ("flowchemy.extract", 3, "everyone", "ai, llm, fields, parse, entities, structured"),
                ("flowchemy.for-each", 0, "everyone", "loop, iterate, repeat, list, items, frame"),
                ("flowchemy.http-request", 8, "everyone", "api, rest, web, url, fetch, call"),
                ("flowchemy.if-else", 0, "everyone", "condition, branch, decision, switch"),
                ("flowchemy.lead-agent", 5, "everyone", "ai, llm, agent, team, helpers, delegate, supervisor, multi-agent"),
                ("flowchemy.llm-chat", 5, "everyone", "ai, llm, model, prompt, assistant, completion"),
                ("flowchemy.presentation", 10, "everyone", "powerpoint, pptx, slides, deck, storyboard"),
                ("flowchemy.prompt-template", 4, "everyone", "prompt, placeholders, variables, fill"),
                ("flowchemy.repeat-until", 0, "everyone", "loop, retry, iterate, while, frame, judge"),
                ("flowchemy.run-tool", 8, "everyone", "script, powershell, python, command, code, execute"),
                ("flowchemy.save-to-store", 9, "everyone", "save, deliver, file, write, document store"),
                ("flowchemy.set-variable", 7, "everyone", "assign, expression, var, value"),
                ("flowchemy.spreadsheet-writer", 9, "everyone", "excel, xlsx, csv, workbook, sheet, export"),
                ("flowchemy.start", 0, "everyone", "begin, run inputs, variables, parameters, form"),
                ("flowchemy.text-input", 1, "everyone", "string, fixed text, constant, note"),
                ("flowchemy.text-output", 9, "everyone", "result, show, display, print"),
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
        Assert.Equal("Flow", catalog.Descriptors.OrderBy(descriptor => descriptor.CategoryOrder).First().Category);
    }
}
