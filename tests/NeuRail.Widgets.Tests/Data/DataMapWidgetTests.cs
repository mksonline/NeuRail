using NeuRail.Core.Ontology;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.TestKit;
using NeuRail.Widgets.Data;
using NeuRail.Widgets.Loaders;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Tests.Data;

/// <summary>Data Map (C6): outputs the named workspace ontology, and its checks.</summary>
public sealed class DataMapWidgetTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Execute_KnownOntology_OutputsItUnderItsSavedName()
    {
        // The document calls itself "sales_model"; Chat checks reads against the name it is saved under (M12.1).
        var document = new OntologyDocument { Name = "sales_model", Id = "https://neurail.local/onto/sales" };
        var harness = new WidgetTestHarness<DataMapWidget>(w => w.OntologyName = " $onto:Sales ", services => services.AddSingleton<IOntologies>(new Ontologies(("Sales", document))));

        await harness.RunAsync(Token);

        var output = harness.Output(w => w.Ontology)!;
        Assert.Equal(("Sales", document.Id), (output.Name, output.Id));
        Assert.Same(document.Classes, output.Classes);
    }

    [Fact]
    public async Task Execute_UnknownOntology_SaysWhichNameIsMissing()
    {
        var harness = new WidgetTestHarness<DataMapWidget>(w => w.OntologyName = "$onto:Gone", services => services.AddSingleton<IOntologies>(new Ontologies()));

        var error = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains("\"Gone\"", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_NoOntology_IsARequiredProperty()
    {
        var harness = new WidgetTestHarness<DataMapWidget>(configureServices: services => services.AddSingleton<IOntologies>(new Ontologies()));

        await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData("$onto:Sales", 0)]
    [InlineData("Sales", 1)]
    [InlineData("$onto:A and $onto:B", 1)]
    public void Validate_OntologyName_MustBeOneReference(string? name, int problems) =>
        Assert.Equal(problems, new DataMapWidget { OntologyName = name }.Validate().Count(issue => issue.Path == "ontologyName"));

    [Theory]
    [InlineData("$onto:Sales", 0)]
    [InlineData("Sales", 1)]
    public void Validate_DataSourceOntology_MustBeOneReference(string name, int problems) =>
        Assert.Equal(problems, new DataSourceWidget { Store = "$store:Docs", Ontology = name }.Validate().Count(issue => issue.Path == "ontology" && issue.Code == IssueCodes.InvalidPropertyValue));

    [Fact]
    public void Widget_RoundTripsThroughJson() =>
        WidgetAssert.RoundTrips<DataMapWidget>(w => w.OntologyName = "$onto:Sales");

    private sealed class Ontologies(params (string Saved, OntologyDocument Document)[] documents) : IOntologies
    {
        public Task<OntologyDocument?> FindAsync(string name, CancellationToken cancellationToken) =>
            Task.FromResult<OntologyDocument?>(documents.FirstOrDefault(d => d.Saved == name).Document);
    }
}
