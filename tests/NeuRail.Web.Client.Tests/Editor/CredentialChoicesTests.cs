using NeuRail.Web.Client.Editor;
using NeuRail.Web.Client.Editor.Properties;
using NeuRail.Web.Client.Tests.TestDoubles;

namespace NeuRail.Web.Client.Tests.Editor;

/// <summary>
/// R1 of M11.2a and R10.5: a model's connection field offers the assistants and never a database, and Data Table's
/// offers only databases.
/// </summary>
public sealed class CredentialChoicesTests
{
    private readonly EditorSession _session = new(new EditorModel(TestWidgets.All), Guid.NewGuid());

    public CredentialChoicesTests()
    {
        _session.SetResources(["Ledger", "Sales"], [], WorkspaceNames.Of([], [], []));
        _session.SetDatabaseCredentials(["ledger"]);
        _session.SetAssistants(["Echo", "Local Ollama"]);
    }

    [Fact]
    public void For_ModelWidget_OffersTheAssistants() =>
        Assert.Equal(["Echo", "Local Ollama"], CredentialChoices.For(_session, TestWidgets.LlmChat));

    [Fact]
    public void For_WidgetWithAQuery_OffersOnlyDatabases() =>
        Assert.Equal(["Ledger"], CredentialChoices.For(_session, TestWidgets.DataTable));

    [Fact]
    public void For_UnknownWidget_OffersTheAssistants() =>
        Assert.Equal(["Echo", "Local Ollama"], CredentialChoices.For(_session, null));
}
