using Bunit;
using NeuRail.Core.Ontology;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Editor;
using NeuRail.Web.Client.Ontologies;
using NeuRail.Web.Client.Tests.TestDoubles;

namespace NeuRail.Web.Client.Tests.Ontologies;

/// <summary>The ontology's text field.</summary>
public sealed class OntologyTextEditorTests : ClientTestContext
{
    [Fact]
    public void Text_LosesFocus_EndsTheStep()
    {
        JSInterop.SetupModule(WorkflowCanvas.ModulePath).Mode = JSRuntimeMode.Loose;
        var model = new OntologyEditorModel();
        model.Load(new OntologyDto(Guid.Empty, "Hr", null, OntologyFormat.Yaml, "name: a", null, null, default, default, null, 1));
        var cut = Render<OntologyTextEditor>(parameters => parameters.Add(editor => editor.Model, model));

        foreach (var text in new[] { "name: ab", "name: abc" })
        {
            cut.On("textarea", each => each.Input(text));
            cut.On("textarea", each => each.Change(text));
        }

        // Two visits to the text are two steps.
        model.Undo();
        Assert.Equal("name: ab", model.Text);
        model.Undo();
        Assert.Equal("name: a", model.Text);
    }
}
