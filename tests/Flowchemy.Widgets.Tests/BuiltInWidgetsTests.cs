using Flowchemy.Core.Catalog;
using Flowchemy.Widgets.Inputs;

namespace Flowchemy.Widgets.Tests;

/// <summary>The built-in catalog matches the table in <c>docs/WIDGET_GUIDE.md</c> §11.</summary>
public sealed class BuiltInWidgetsTests
{
    [Fact]
    public void Catalog_WidgetsAssembly_HasTheIterationOneWidgets()
    {
        var catalog = WidgetCatalog.FromAssemblies([typeof(TextInputWidget).Assembly]);

        Assert.Equal(
            [
                ("flowchemy.brief", "Brief", "Prompts"),
                ("flowchemy.document-loader", "Document Loader", "Loaders"),
                ("flowchemy.http-request", "HTTP Request", "Tools"),
                ("flowchemy.llm-chat", "LLM Chat", "Models"),
                ("flowchemy.prompt-template", "Prompt Template", "Prompts"),
                ("flowchemy.run-tool", "Run Tool", "Tools"),
                ("flowchemy.save-to-store", "Save to Store", "Outputs"),
                ("flowchemy.set-variable", "Set Variable", "Logic"),
                ("flowchemy.text-input", "Text Input", "Inputs"),
                ("flowchemy.text-output", "Text Output", "Outputs"),
            ],
            catalog.Descriptors.Select(descriptor => (descriptor.TypeId, descriptor.Name, descriptor.Category)).OrderBy(widget => widget.TypeId, StringComparer.Ordinal));
        Assert.All(catalog.Descriptors, descriptor =>
        {
            Assert.Equal(1, descriptor.Version);
            Assert.False(string.IsNullOrWhiteSpace(descriptor.Icon));
            Assert.False(string.IsNullOrWhiteSpace(descriptor.Description));
        });
    }
}
