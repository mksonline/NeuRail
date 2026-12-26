using NeuRail.Core.Data;
using NeuRail.Core.Model;
using NeuRail.Core.Ontology;
using NeuRail.Core.References;
using NeuRail.Core.Serialization;
using NeuRail.Core.Services;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Credentials;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Spreadsheets;
using NeuRail.TestKit;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Infrastructure.Tests.Tables;

/// <summary>
/// The bonus demo's files (<see cref="BonusDemo"/>, <c>scripts/make-bonus-demo.cs</c>) do what demo step 1 of Iteration 9
/// says, on the real table source: with Employees linked, Salaries isn't read and Chat says so; once it is linked, the
/// amounts are masked.
/// </summary>
public sealed class BonusDemoTests : IAsyncLifetime
{
    private static readonly TableSource Employees = new(BonusDemo.DatabaseCredential, "Employees", BonusDemo.OntologyName);

    private static readonly TableSource Salaries = new(BonusDemo.DatabaseCredential, "Salaries", BonusDemo.OntologyName);

    private readonly ByteStores _stores = new();
    private TestHost _host = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _host = await TestHost.StartAsync(services => services.AddScoped<IDocumentStores>(_ => _stores));
        _stores.Files[BonusDemo.DatabaseFile] = InvoicesDb.Create(BonusDemo.CreateSql());
        using (var workbook = new MemoryStream())
        {
            await new OpenXmlSpreadsheetWriter().WriteXlsxAsync([BonusDemo.Bonuses()], workbook, Token);
            _stores.Files[BonusDemo.WorkbookFile] = workbook.ToArray();
        }

        await using var scope = _host.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
        db.DocumentStores.Add(new DocumentStore { Id = Guid.NewGuid(), Name = BonusDemo.StoreName, Kind = DocumentStoreKind.Local, Root = "Documents", Folder = "bonus" });
        var now = DateTime.UtcNow;
        db.Ontologies.Add(new OntologyRecord { Id = Guid.NewGuid(), Name = BonusDemo.OntologyName, Document = BonusDemo.Ontology.ReplaceLineEndings("\n"), Format = OntologyFormat.Yaml, CreatedAt = now, UpdatedAt = now });
        await db.SaveChangesAsync(Token);
        var settings = new Dictionary<string, string?> { ["engine"] = "sqlite", ["store"] = $"$store:{BonusDemo.StoreName}", ["path"] = BonusDemo.DatabaseFile };
        var created = await scope.ServiceProvider.GetRequiredService<CredentialService>()
            .CreateAsync(new(BonusDemo.DatabaseCredential, "database", settings, new Dictionary<string, string?>()), new AuditActor("user-1"), Token);
        Assert.Empty(created.Problems);
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Fact]
    public void Files_OntologyAndProject_ReadWithoutAProblem()
    {
        var ontology = OntologySerializer.Read(BonusDemo.Ontology);
        var project = ProjectSerializer.Read(BonusDemo.Files()[BonusDemo.ProjectFile]);

        Assert.Empty(ontology.Issues);
        Assert.Empty(OntologyValidator.Default.Validate(ontology.Document!));
        Assert.Empty(project.Issues);
        // The workspace takes these names as they are: an ontology's and a store's name has no hyphen or space.
        Assert.True(ReferenceNames.IsValid(BonusDemo.OntologyName));
        Assert.True(ReferenceNames.IsValid(BonusDemo.StoreName));
        // The editor opens a project's main workflow. Step 1 starts with Employees linked to the Hub and no card that reads Salaries.
        var workflow = Assert.Single(project.Project!.Workflows);
        Assert.Equal(WorkflowDocument.MainId, workflow.Id);
        Assert.Contains(workflow.Links, link => link is { From: "employees.source", To: "hub.tables" });
        Assert.DoesNotContain(workflow.Widgets, widget => widget.Properties?.ToJsonString().Contains("Salaries", StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task Step1_OnlyEmployeesLinked_SalariesIsNotRead_AndChatSaysSo()
    {
        var chat = await ChatRun.AskAsync(_host, null, BonusDemo.Question, Employees);

        Assert.Equal("Employees", Assert.Single(chat.Asked).Table);
        Assert.Contains("Elena", chat.Sent, StringComparison.Ordinal);
        Assert.DoesNotContain("Salaries", chat.Sent, StringComparison.Ordinal);
        Assert.DoesNotContain("145000", chat.Everything.Replace(",", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Contains("Salary: its table Salaries in hr-db isn't linked.", chat.Answer, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Step1_SalariesLinkedToo_TheAmountsAreMasked()
    {
        var chat = await ChatRun.AskAsync(_host, null, BonusDemo.Question, Employees, Salaries);

        Assert.Equal(["Employees", "Salaries"], chat.Asked.Select(query => query.Table));
        Assert.Contains("<data thing=\"Salary\">", chat.Sent, StringComparison.Ordinal);
        Assert.Contains(SensitivityHints.Mask, chat.Sent, StringComparison.Ordinal);
        Assert.DoesNotContain("145000", chat.Everything.Replace(",", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.DoesNotContain("Not everything was read", chat.Answer, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Bonuses_TheSheetLinked_IsReadAsTheOntologyNamesIt()
    {
        var bonus = new TableSource($"$store:{BonusDemo.StoreName}", $"{BonusDemo.WorkbookFile}#{BonusDemo.BonusSheet}", BonusDemo.OntologyName);

        var chat = await ChatRun.AskAsync(_host, null, "List every bonus.", bonus);

        Assert.Equal(BonusDemo.BonusSheet, Assert.Single(chat.Asked).Sheet);
        Assert.Contains("<data thing=\"Bonus\">", chat.Sent, StringComparison.Ordinal);
    }
}
