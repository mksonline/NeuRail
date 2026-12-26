using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using NeuRail.Core.Model;
using NeuRail.Core.Ontology;
using NeuRail.Core.Runs;
using NeuRail.Infrastructure.Spreadsheets;
using NeuRail.TestKit;
using NeuRail.Web.Client.Api;
using Microsoft.Data.Sqlite;

namespace NeuRail.Web.Tests.Api;

/// <summary>What the bonus demo's README asks for once, in a test's app: the folder's files, the store, the assistant, the database connection and the ontology.</summary>
internal static class BonusDemoSite
{
    /// <summary>Signs in and sets the demo up.</summary>
    /// <param name="factory">The app.</param>
    /// <param name="people">How many people the database and the workbook have.</param>
    /// <param name="cancellationToken">Cancels the calls.</param>
    /// <returns>The signed-in client.</returns>
    public static async Task<HttpClient> SeedAsync(NeuRailAppFactory factory, int people, CancellationToken cancellationToken)
    {
        var client = await factory.SignedInClientAsync("ada@neurail.test");
        var folder = Path.Join(factory.DocumentsDirectory, "bonus");
        Directory.CreateDirectory(folder);
        await using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.Join(folder, BonusDemo.DatabaseFile), Pooling = false }.ToString()))
        {
            await connection.OpenAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = BonusDemo.CreateSql(people);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var workbook = File.Create(Path.Join(folder, BonusDemo.WorkbookFile)))
        {
            await new OpenXmlSpreadsheetWriter().WriteXlsxAsync([BonusDemo.Bonuses(people)], workbook, cancellationToken);
        }

        await CreatedAsync(client, "document-stores", new DocumentStoreInputDto(BonusDemo.StoreName, null, DocumentStoreKind.Local, "Documents", "bonus", false, false, [".db", ".xlsx"]), cancellationToken);
        await CreatedAsync(client, "assistants", AssistantSeeds.Echo(BonusDemo.ModelAssistant), cancellationToken);
        await CreatedAsync(client, "credentials", new CredentialInputDto(
            BonusDemo.DatabaseCredential,
            "database",
            new Dictionary<string, string?> { ["engine"] = "sqlite", ["store"] = $"$store:{BonusDemo.StoreName}", ["path"] = BonusDemo.DatabaseFile },
            new Dictionary<string, string?>()), cancellationToken);
        await CreatedAsync(client, "ontologies", new OntologyInputDto(BonusDemo.OntologyName, null, OntologyFormat.Yaml, BonusDemo.Ontology), cancellationToken);
        return client;
    }

    /// <summary>Runs a workflow of a project and gives every event of the run.</summary>
    /// <param name="client">The signed-in client.</param>
    /// <param name="projectId">The project.</param>
    /// <param name="workflow">The workflow, as the editor sends it.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <returns>The run's events, in order.</returns>
    public static async Task<List<RunEvent>> RunAsync(HttpClient client, Guid projectId, WorkflowDocument workflow, CancellationToken cancellationToken)
    {
        var response = await client.PostAsJsonAsync($"api/v1/projects/{projectId}/workflows/main/runs", new RunRequestDto(workflow), cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(cancellationToken));
        var events = new List<RunEvent>();
        await foreach (var data in ServerSentEvents.ReadAsync(reader, cancellationToken))
        {
            events.Add(JsonSerializer.Deserialize<RunEvent>(data, JsonSerializerOptions.Web)!);
        }

        return events;
    }

    private static async Task CreatedAsync<T>(HttpClient client, string what, T body, CancellationToken cancellationToken) =>
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync($"api/v1/{what}", body, cancellationToken)).StatusCode);
}
