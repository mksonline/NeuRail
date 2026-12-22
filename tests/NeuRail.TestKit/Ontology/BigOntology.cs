using System.Globalization;
using NeuRail.Core.Ontology;

namespace NeuRail.TestKit.Ontology;

/// <summary>A large ontology for speed checks: confirmed things spread over five sources, with links between them.</summary>
public static class BigOntology
{
    private const int Sources = 5;

    /// <summary>Writes the ontology.</summary>
    /// <param name="things">How many things.</param>
    /// <param name="links">How many links, spread over the things; most stay in their source.</param>
    /// <returns>The document as YAML, as Core's writer writes it.</returns>
    public static string Yaml(int things, int links) => OntologySerializer.Write(Document(things, links), OntologyFormat.Yaml);

    /// <summary>Builds the ontology.</summary>
    /// <param name="things">How many things.</param>
    /// <param name="links">How many links.</param>
    /// <returns>The document.</returns>
    public static OntologyDocument Document(int things, int links)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(things, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(links);
        var held = Enumerable.Range(0, links).ToLookup(link => link % things);
        return new OntologyDocument
        {
            Id = "https://neurail.local/onto/big",
            Name = "big",
            Imports = ["linkml:types"],
            DefaultRange = "string",
            Classes = new OntologyMap<OntologyClass>(Enumerable.Range(0, things).Select(thing => new KeyValuePair<string, OntologyClass>(Name(thing), new OntologyClass
            {
                Slots = [Text($"id_{thing}"), Text($"label_{thing}"), .. held[thing].Select(link => Text($"link_{link}"))],
            }
                .WithAnnotation(OntologyAnnotations.Source, Text($"source-{thing % Sources}"))
                .WithAnnotation(OntologyAnnotations.Table, Text($"table_{thing}"))
                .WithAnnotation(OntologyAnnotations.Status, OntologyAnnotations.Confirmed)))),
            Slots = new OntologyMap<OntologySlot>(
            [
                .. Enumerable.Range(0, things).SelectMany(thing => new[]
                {
                    new KeyValuePair<string, OntologySlot>(Text($"id_{thing}"), new OntologySlot { Identifier = true, Range = "integer" }),
                    new KeyValuePair<string, OntologySlot>(Text($"label_{thing}"), new OntologySlot()),
                }),
                .. Enumerable.Range(0, links).Select(link => new KeyValuePair<string, OntologySlot>(
                    Text($"link_{link}"), new OntologySlot { Range = Name(Target(link, things)), Title = "belongs to" }.WithAnnotation(OntologyAnnotations.Status, OntologyAnnotations.Confirmed))),
            ]),
        };
    }

    // Every fourth link goes to the next source's things; the others stay in their own.
    private static int Target(int link, int things) => (int)(((link % things) + (Sources * (1L + (link * 7L % 11))) + (link % 4 == 0 ? 1 : 0)) % things);

    private static string Name(int thing) => Text($"Thing{thing}");

    private static string Text(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
