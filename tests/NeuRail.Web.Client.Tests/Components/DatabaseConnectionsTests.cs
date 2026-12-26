using Bunit;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Components;
using NeuRail.Web.Client.Tests.TestDoubles;
using Microsoft.AspNetCore.Components;

namespace NeuRail.Web.Client.Tests.Components;

/// <summary>
/// The database connections on the Credentials page (R1.16): forms built from each kind's fields, write-only secrets,
/// local or external, Test. The kinds here stand for any kind that isn't an assistant's provider; a provider gets no
/// Add button (DEC-171).
/// </summary>
public sealed class DatabaseConnectionsTests : ClientTestContext
{
    public DatabaseConnectionsTests()
    {
        Api.Kinds.Add(new CredentialKindDto("echo", "Echo (offline)", []));
        Api.Kinds.Add(new CredentialKindDto("ollama", "Ollama", [
            new CredentialFieldDto("baseUrl", "Base URL", false, true, "http://localhost:11434", "http://localhost:11434", "Where Ollama listens."),
        ]));
        Api.Kinds.Add(new CredentialKindDto("openai-compatible", "OpenAI-compatible", [
            new CredentialFieldDto("baseUrl", "Base URL", false, true, "https://api.openai.com/v1", null, null),
            new CredentialFieldDto("apiKey", "API key", true, false, null, null, "Leave it empty for local servers."),
        ]));
    }

    [Fact]
    public void Render_Prerendering_ShowsLoadingAndCallsNothing()
    {
        SetRendererInfo(new RendererInfo("Static", isInteractive: false));

        var cut = Render<DatabaseConnections>();

        Assert.NotNull(cut.Find("#loading"));
        Assert.Empty(Api.Calls);
    }

    [Fact]
    public void Render_Kinds_OfferOneAddButtonEach()
    {
        var cut = Render<DatabaseConnections>();

        Assert.Equal(["Add Echo (offline)", "Add Ollama", "Add OpenAI-compatible"], cut.FindAll("[id^=add-]").Select(button => button.TextContent.Trim()));
        Assert.Equal("No database connections yet.", cut.Find("#empty").TextContent);
    }

    [Fact]
    public void Render_AnAssistantsProvider_GetsNoAddButton()
    {
        Api.Kinds.Add(new CredentialKindDto("claude", "Claude", [new CredentialFieldDto("apiKey", "API key", true, true, null, null, null)], IsAssistant: true));

        var cut = Render<DatabaseConnections>();

        Assert.Empty(cut.FindAll("#add-claude"));
        Assert.Equal(3, cut.FindAll("[id^=add-]").Count);
    }

    [Fact]
    public void Render_Credentials_ShowKindUrlSecretAndWhereDataGoes()
    {
        var local = AddCredential("Local Ollama", "ollama", "http://localhost:11434", hasSecret: false, isLocal: true);
        var hosted = AddCredential("OpenAI", "openai-compatible", "https://api.example.test/v1", hasSecret: true, isLocal: false);

        var cut = Render<DatabaseConnections>();

        Assert.Equal("Ollama · http://localhost:11434", cut.Find($"#summary-{local.Id}").TextContent);
        Assert.Equal("OpenAI-compatible · https://api.example.test/v1 · secret saved", cut.Find($"#summary-{hosted.Id}").TextContent);
        Assert.NotNull(cut.Find($"#local-{local.Id}"));
        Assert.NotNull(cut.Find($"#external-{hosted.Id}"));
    }

    [Fact]
    public void Render_UnknownKind_ShowsTheKindId()
    {
        var old = AddCredential("Old", "retired-kind", null, hasSecret: false, isLocal: true);

        var cut = Render<DatabaseConnections>();

        Assert.Equal("retired-kind", cut.Find($"#summary-{old.Id}").TextContent);
    }

    [Fact]
    public void Add_Kind_BuildsTheFormFromItsFieldsWithDefaults()
    {
        var cut = Render<DatabaseConnections>();

        cut.On("#add-ollama", each => each.Click());

        Assert.Contains("New Ollama connection", cut.Find("#form").TextContent, StringComparison.Ordinal);
        Assert.Equal("http://localhost:11434", Field(cut, "field-baseUrl").GetAttribute("value"));
        Assert.Empty(cut.FindAll("[id^=add-]"));
    }

    [Fact]
    public void Add_SecretField_IsAPasswordTheBrowserWontFillIn()
    {
        var cut = Render<DatabaseConnections>();

        cut.On("#add-openai-compatible", each => each.Click());

        var apiKey = Field(cut, "field-apiKey");
        Assert.Equal("password", apiKey.GetAttribute("type"));
        Assert.Equal("new-password", apiKey.GetAttribute("autocomplete"));
        Assert.Equal("off", Field(cut, "field-baseUrl").GetAttribute("autocomplete"));
    }

    [Fact]
    public void Save_New_SendsSettingsAndTypedSecretsThenListsIt()
    {
        var cut = Render<DatabaseConnections>();
        cut.On("#add-openai-compatible", each => each.Click());
        cut.On(screen => Field(screen, "name").Input("OpenAI"));
        cut.On(screen => Field(screen, "field-baseUrl").Input("https://api.example.test/v1"));
        cut.On(screen => Field(screen, "field-apiKey").Input("sk-test"));

        cut.On("#save", each => each.Click());

        var saved = Assert.Single(Api.SavedCredentials);
        Assert.Equal(("OpenAI", "openai-compatible"), (saved.Name, saved.Kind));
        Assert.Equal("https://api.example.test/v1", saved.Settings["baseUrl"]);
        Assert.Equal("sk-test", saved.Secrets["apiKey"]);
        Assert.Empty(cut.FindAll("#form"));
        Assert.Single(cut.FindAll(".credential"));
    }

    [Fact]
    public void Save_EmptySecret_IsNotSent()
    {
        var cut = Render<DatabaseConnections>();
        cut.On("#add-openai-compatible", each => each.Click());
        cut.On(screen => Field(screen, "name").Input("Local server"));
        cut.On(screen => Field(screen, "field-baseUrl").Input("http://localhost:8080/v1"));

        cut.On("#save", each => each.Click());

        Assert.Empty(Assert.Single(Api.SavedCredentials).Secrets);
    }

    [Fact]
    public void Save_Problems_AreShownOnTheirFields()
    {
        Api.FailWith(nameof(INeuRailApi.CreateCredentialAsync), new ApiException("The credential has problems.", 400, new Dictionary<string, string[]>
        {
            ["name"] = ["Enter a name of 1 to 100 characters."],
            ["baseUrl"] = ["Use an http or https address.", "Private addresses aren't allowed."],
        }));
        var cut = Render<DatabaseConnections>();
        cut.On("#add-ollama", each => each.Click());

        cut.On("#save", each => each.Click());

        Assert.Contains("Enter a name of 1 to 100 characters.", cut.Find("#form").TextContent, StringComparison.Ordinal);
        Assert.Contains("Use an http or https address. Private addresses aren't allowed.", cut.Find("#form").TextContent, StringComparison.Ordinal);
        Assert.Empty(cut.FindAll("#error"));
    }

    [Fact]
    public void Save_OtherFailure_ShowsTheMessageAndKeepsTheForm()
    {
        Api.FailWith(nameof(INeuRailApi.CreateCredentialAsync), new ApiException("The server answered 500.", 500));
        var cut = Render<DatabaseConnections>();
        cut.On("#add-echo", each => each.Click());

        cut.On("#save", each => each.Click());

        Assert.Equal("The server answered 500.", cut.Find("#error").TextContent.Trim());
        Assert.NotNull(cut.Find("#form"));
    }

    [Fact]
    public void Edit_Existing_PrefillsSettingsButNeverTheSecret()
    {
        var hosted = AddCredential("OpenAI", "openai-compatible", "https://api.example.test/v1", hasSecret: true, isLocal: false);
        var cut = Render<DatabaseConnections>();

        cut.On($"#edit-{hosted.Id}", each => each.Click());

        Assert.Contains("Edit OpenAI-compatible connection", cut.Find("#form").TextContent, StringComparison.Ordinal);
        Assert.Equal("OpenAI", Field(cut, "name").GetAttribute("value"));
        Assert.Equal("https://api.example.test/v1", Field(cut, "field-baseUrl").GetAttribute("value"));
        var apiKey = Field(cut, "field-apiKey");
        Assert.True(string.IsNullOrEmpty(apiKey.GetAttribute("value")));
        Assert.Equal("Saved; type a new value to replace it", apiKey.GetAttribute("placeholder"));
    }

    [Fact]
    public void Edit_SavedWithoutTypingTheSecret_KeepsIt()
    {
        var hosted = AddCredential("OpenAI", "openai-compatible", "https://api.example.test/v1", hasSecret: true, isLocal: false);
        var cut = Render<DatabaseConnections>();
        cut.On($"#edit-{hosted.Id}", each => each.Click());
        cut.On(screen => Field(screen, "name").Input("OpenAI (work)"));

        cut.On("#save", each => each.Click());

        var saved = Assert.Single(Api.SavedCredentials);
        Assert.Equal("OpenAI (work)", saved.Name);
        Assert.Empty(saved.Secrets);
        Assert.Contains($"UpdateCredential OpenAI (work)", Api.Calls);
    }

    [Fact]
    public void Edit_KindTheServerNoLongerOffers_ExplainsWhatToDo()
    {
        var old = AddCredential("Old", "retired-kind", null, hasSecret: false, isLocal: true);
        var cut = Render<DatabaseConnections>();

        cut.On($"#edit-{old.Id}", each => each.Click());

        Assert.Contains("no longer offers the kind \"retired-kind\"", cut.Find("#error").TextContent, StringComparison.Ordinal);
        Assert.Empty(cut.FindAll("#form"));
    }

    [Fact]
    public void Edit_ModelsConnectionLeftBehind_SendsToAssistants()
    {
        Api.Kinds.Add(new CredentialKindDto("claude", "Claude", [], IsAssistant: true));
        var old = AddCredential("Old", "claude", null, hasSecret: true, isLocal: false);
        var cut = Render<DatabaseConnections>();

        cut.On($"#edit-{old.Id}", each => each.Click());

        Assert.Contains("Add it under Assistants, then delete it here.", cut.Find("#error").TextContent, StringComparison.Ordinal);
        Assert.Empty(cut.FindAll("#form"));
    }

    [Fact]
    public void Cancel_HidesTheForm()
    {
        var cut = Render<DatabaseConnections>();
        cut.On("#add-echo", each => each.Click());

        cut.On("#cancel", each => each.Click());

        Assert.Empty(cut.FindAll("#form"));
        Assert.Empty(Api.SavedCredentials);
    }

    [Fact]
    public void Test_Passing_ShowsTheResult()
    {
        var echo = AddCredential("Echo", "echo", null, hasSecret: false, isLocal: true);
        Api.TestResults[echo.Id] = new CredentialTestDto(true, "Echo works offline.", null);
        var cut = Render<DatabaseConnections>();

        cut.On($"#test-{echo.Id}", each => each.Click());

        var result = cut.Find($"#result-{echo.Id}");
        Assert.Contains("Echo works offline.", result.TextContent, StringComparison.Ordinal);
        Assert.Contains("mud-alert-text-success", result.ClassName, StringComparison.Ordinal);
    }

    [Fact]
    public void Test_Failing_ShowsTheMessageAndTheRecommendation()
    {
        var ollama = AddCredential("Local Ollama", "ollama", "http://localhost:11434", hasSecret: false, isLocal: true);
        Api.TestResults[ollama.Id] = new CredentialTestDto(false, "Ollama isn't answering.", "Start Ollama, then try again.");
        var cut = Render<DatabaseConnections>();

        cut.On($"#test-{ollama.Id}", each => each.Click());

        var result = cut.Find($"#result-{ollama.Id}");
        Assert.Contains("Ollama isn't answering. Start Ollama, then try again.", result.TextContent, StringComparison.Ordinal);
        Assert.Contains("mud-alert-text-warning", result.ClassName, StringComparison.Ordinal);
    }

    [Fact]
    public void Delete_Confirmed_RemovesTheCredentialAndItsResult()
    {
        var echo = AddCredential("Echo", "echo", null, hasSecret: false, isLocal: true);
        var cut = Render<DatabaseConnections>();
        cut.On($"#test-{echo.Id}", each => each.Click());
        cut.On($"#delete-{echo.Id}", each => each.Click());

        cut.On("#confirm-delete", each => each.Click());

        Assert.Contains($"DeleteCredential {echo.Id}", Api.Calls);
        Assert.Equal("No database connections yet.", cut.Find("#empty").TextContent);
    }

    [Theory]
    [InlineData("database", 1)]
    [InlineData("echo", 0)]
    public void Delete_ADatabase_SaysThatItsOntologyGoesToo(string kind, int said)
    {
        var credential = AddCredential("Data", kind, null, hasSecret: false, isLocal: true);
        var cut = Render<DatabaseConnections>();
        Assert.Empty(cut.FindAll("#delete-also"));

        cut.On($"#delete-{credential.Id}", each => each.Click());

        cut.WaitForAssertion(() => Assert.Single(cut.FindAll("#confirm-delete")));
        Assert.Equal(said, cut.FindAll("#delete-also").Count);
    }

    [Fact]
    public void Delete_Kept_DeletesNothing()
    {
        var echo = AddCredential("Echo", "echo", null, hasSecret: false, isLocal: true);
        var cut = Render<DatabaseConnections>();
        cut.On($"#delete-{echo.Id}", each => each.Click());

        cut.On("#keep", each => each.Click());

        Assert.DoesNotContain(Api.Calls, call => call.StartsWith("DeleteCredential", StringComparison.Ordinal));
        Assert.NotNull(cut.Find($"#delete-{echo.Id}"));
    }

    [Fact]
    public void Load_Failure_ShowsTheMessage()
    {
        Api.FailWith(nameof(INeuRailApi.GetCredentialKindsAsync), new ApiException("The server answered 500.", 500));

        var cut = Render<DatabaseConnections>();

        Assert.Equal("The server answered 500.", cut.Find("#error").TextContent.Trim());
    }

    private CredentialDto AddCredential(string name, string kind, string? baseUrl, bool hasSecret, bool isLocal)
    {
        var settings = baseUrl is null ? new Dictionary<string, string>() : new Dictionary<string, string> { ["baseUrl"] = baseUrl };
        var credential = new CredentialDto(Api.NextId(), name, kind, settings, hasSecret, isLocal, FakeNeuRailApi.Now);
        Api.Credentials.Add(credential);
        return credential;
    }
}
