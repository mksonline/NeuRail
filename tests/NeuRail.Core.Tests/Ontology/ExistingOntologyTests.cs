using System.Text;
using NeuRail.Core.Ontology;
using NeuRail.TestKit;

namespace NeuRail.Core.Tests.Ontology;

/// <summary>
/// An ontology from before the layers (R6.12): what every fixture opens as, the problems it has and what Chat is told of it
/// are written down in <c>Written/existing.txt</c> as they were before M21, and stay so.
/// </summary>
public sealed class ExistingOntologyTests
{
    private const string Question = "Which customer, order, employee, invoice or product is the largest, and why?";

    [Fact]
    public void EveryFixture_OpensValidatesAndAnswersAsBefore() =>
        Assert.Equal(Fixtures.ReadOntology("Written.existing.txt").ReplaceLineEndings("\n").Trim(), Now().Trim());

    private static string Now()
    {
        var text = new StringBuilder();
        foreach (var file in Fixtures.Ontologies)
        {
            var document = OntologySerializer.Read(Fixtures.ReadOntology(file)).Document!;
            text.Append("== ").Append(file).Append('\n');
            foreach (var issue in OntologyValidator.Default.Validate(document))
            {
                text.Append(issue.Code).Append(' ').Append(issue.Severity).Append(' ').Append(issue.Path).Append(": ").Append(issue.Message).Append('\n');
            }

            text.Append(OntologyContextPackBuilder.Build(document, Question).Text).Append('\n');
        }

        return text.ToString().ReplaceLineEndings("\n");
    }
}
