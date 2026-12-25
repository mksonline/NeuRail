using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.TestKit;
using NeuRail.Widgets.Models;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Infrastructure.Tests.Tables;

/// <summary>One run of Chat on a host's own table source, with the Echo model.</summary>
/// <param name="Asked">The reads it asked the source for.</param>
/// <param name="Sent">Every message the model was sent.</param>
/// <param name="Told">The instructions, with the pack.</param>
/// <param name="Answer">The answer.</param>
/// <param name="Traced">What the run traced.</param>
internal sealed record ChatRun(IReadOnlyList<DataTableQuery> Asked, string Sent, string Told, string Answer, string Traced)
{
    /// <summary>Everything that leaves the widget: to the model, to the answer and to the trace.</summary>
    public string Everything => Sent + Answer + Traced;

    /// <summary>Runs Chat with the tables linked.</summary>
    /// <param name="host">The host whose table source reads.</param>
    /// <param name="ontology">The ontology linked to Chat; <see langword="null"/> to use the tables' own.</param>
    /// <param name="question">The question.</param>
    /// <param name="tables">The linked tables.</param>
    public static async Task<ChatRun> AskAsync(TestHost host, OntologyDocument? ontology, string question, params TableSource[] tables)
    {
        await using var scope = host.CreateScope();
        var asked = new AskedTables(scope.ServiceProvider.GetRequiredService<IDataTableSource>());
        var harness = new WidgetTestHarness<ChatWidget>(
            w =>
            {
                w.Credential = new CredentialRef("Local");
                w.Model = "llama3.2";
            },
            services => services.AddSingleton<IDataTableSource>(asked).AddSingleton(scope.ServiceProvider.GetRequiredService<IOntologies>()));
        foreach (var table in tables)
        {
            harness.WithInput(w => w.Tables, table);
        }

        if (ontology is not null)
        {
            harness.WithInput(w => w.Ontology, ontology);
        }

        await harness.WithInput(w => w.Question, question).RunAsync(TestContext.Current.CancellationToken);

        var messages = harness.ChatClients.Sent.SelectMany(sent => sent).ToList();
        var traces = harness.Traces.Select(trace => trace.Message + string.Concat(trace.Details?.Values ?? []));
        return new ChatRun(
            asked.Queries,
            string.Join("\n", messages.Select(message => message.Text)),
            messages.Count > 0 ? messages[0].Text : string.Empty,
            harness.Output(w => w.Answer)!.Text,
            string.Join("\n", traces));
    }

    private sealed class AskedTables(IDataTableSource inner) : IDataTableSource
    {
        public List<DataTableQuery> Queries { get; } = [];

        public Task<Table> ReadAsync(DataTableQuery query, CancellationToken cancellationToken)
        {
            Queries.Add(query);
            return inner.ReadAsync(query, cancellationToken);
        }
    }
}
