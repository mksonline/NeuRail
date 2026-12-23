using System.Globalization;
using System.Text.Json.Nodes;
using Bunit;
using NeuRail.Core.Widgets;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Editor;
using NeuRail.Web.Client.Editor.Properties;
using NeuRail.Web.Client.Tests.TestDoubles;

namespace NeuRail.Web.Client.Tests.Editor;

/// <summary>
/// The property editors chosen by editor key (R1.18), the reference pickers (R1.50) and the Expression field (R1.49).
/// </summary>
public sealed class PropertyEditorTests : ClientTestContext
{
    private readonly EditorModel _model = new(TestWidgets.All);
    private readonly EditorSession _session;
    private readonly StoredFileDto _file = new(Guid.NewGuid(), "sample.md", 10, FakeNeuRailApi.Now);

    public PropertyEditorTests()
    {
        _session = new EditorSession(_model, Guid.NewGuid());
        _model.AddNode("test.fields", 0, 0);
        _model.AddNode("flowchemy.llm-chat", 0, 0);
        _model.AddNode("flowchemy.prompt-template", 0, 0);
        _model.AddNode("flowchemy.document-loader", 0, 0);
        _session.SetResources(["Echo", "Local Ollama"], [_file], WorkspaceNames.Of(["Audience", "Tone"], ["OpenAIKey"], ["Docs"]));
    }

    [Fact]
    public void Registry_FindsEachBuiltInEditorAndFallsBackToText()
    {
        var registry = new PropertyEditorRegistry();

        Assert.Equal(typeof(ExpressionPropertyEditor), registry.Find(Editors.Expression));
        Assert.Equal(typeof(StorePropertyEditor), registry.Find(Editors.Store));
        Assert.Equal(typeof(TextPropertyEditor), registry.Find("acme.unknown"));
        registry.Register<StorePropertyEditor>("acme.unknown");
        Assert.Equal(typeof(StorePropertyEditor), registry.Find("acme.unknown"));
    }

    [Fact]
    public void Text_Typed_SetsTheValue()
    {
        var cut = RenderField("fields", "path");

        cut.On("input", each => each.Change("docs/$var:Audience.md"));

        Assert.Equal("docs/$var:Audience.md", Value("fields", "path"));
    }

    [Fact]
    public void Text_ClearedWhenOptional_RemovesTheValue()
    {
        _model.SetProperty("fields", "path", JsonValue.Create("x"));
        var cut = RenderField("fields", "path");

        cut.On("input", each => each.Change(string.Empty));

        Assert.False(_model.Find("fields")!.IsSet("path"));
    }

    [Fact]
    public void Text_ClearedWhenRequired_KeepsAnEmptyValueAndSaysItIsRequired()
    {
        _model.SetProperty("llm-chat", "model", JsonValue.Create("echo"));
        var cut = RenderField("llm-chat", "model");

        cut.On("input", each => each.Change(string.Empty));

        Assert.Equal(string.Empty, Value("llm-chat", "model"));
        Assert.Contains("\"Model\" is required. Set it in the widget, or under \"model\" in the file. (FCH3004)", cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Text_PickerInAPlainField_OffersVariablesOnly()
    {
        RenderHosts();
        var cut = RenderField("fields", "path");

        cut.On("button[aria-label='Insert a reference into Path']", each => each.Click());

        Assert.Equal(["$var:Audience", "$var:Tone"], Popovers.FindAll(".mud-menu-item").Select(item => item.TextContent.Trim()));
        ClickMenuItem("$var:Tone");
        Assert.Equal("$var:Tone", Value("fields", "path"));
    }

    [Fact]
    public void Text_PickerInAFieldSentToAServer_OffersApiKeysToo()
    {
        RenderHosts();
        _model.SetProperty("fields", "authorization", JsonValue.Create("Bearer"));
        var cut = RenderField("fields", "authorization");

        cut.On("button[aria-label='Insert a reference into Authorization']", each => each.Click());
        ClickMenuItem("$api:OpenAIKey");

        Assert.Equal("Bearer $api:OpenAIKey", Value("fields", "authorization"));
    }

    [Fact]
    public void Text_PickerWithoutNames_SaysWhereToAddThem()
    {
        RenderHosts();
        _session.SetResources([], [], WorkspaceNames.Of([], [], []));
        var cut = RenderField("fields", "path");

        cut.On("button[aria-label='Insert a reference into Path']", each => each.Click());

        Assert.Contains("No variables yet. Add one on the Variables page.", Popovers.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void MultilineText_Expand_EditsInALargerDialog()
    {
        var dialogs = RenderHosts();
        var cut = RenderField("prompt-template", "template");

        cut.On("button[aria-label='Open a larger editor for Template']", each => each.Click());
        dialogs.On("#long-text", each => each.Input("Write to {input}."));
        dialogs.On("#long-text-done", each => each.Click());

        Assert.Equal("Write to {input}.", Value("prompt-template", "template"));
    }

    [Fact]
    public void MultilineText_ExpandCancelled_KeepsTheText()
    {
        var dialogs = RenderHosts();
        _model.SetProperty("prompt-template", "template", JsonValue.Create("Kept"));
        var cut = RenderField("prompt-template", "template");

        cut.On("button[aria-label='Open a larger editor for Template']", each => each.Click());
        dialogs.On("#long-text", each => each.Input("Lost"));
        dialogs.On("#long-text-cancel", each => each.Click());

        Assert.Equal("Kept", Value("prompt-template", "template"));
    }

    [Fact]
    public async Task TextEditDialog_NoDialogService_Throws()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() => TextEditDialog.ShowAsync(null!, "Title", "Text"));
    }

    [Fact]
    public void Number_Whole_StoresAWholeNumberAndShowsIt()
    {
        _session.View = EditorView.Expert;
        var cut = RenderField("llm-chat", "maxOutputTokens");

        cut.On("input", each => each.Change("512"));

        Assert.Equal(512L, _model.Find("llm-chat")!.Properties["maxOutputTokens"]!.GetValue<long>());
        Assert.Equal("512", cut.Find("input").GetAttribute("value"));
    }

    [Fact]
    public void Number_Decimal_StoresItAndClearingRestoresTheDefault()
    {
        var cut = RenderField("llm-chat", "temperature");

        cut.On("input", each => each.Change("1.5"));
        Assert.Equal(1.5, _model.Find("llm-chat")!.Properties["temperature"]!.GetValue<double>());

        cut.On("input", each => each.Change(string.Empty));
        Assert.False(_model.Find("llm-chat")!.IsSet("temperature"));
    }

    [Fact]
    public void Toggle_Clicked_StoresTheChoice()
    {
        var cut = RenderField("fields", "enabled");

        cut.On("input", each => each.Change(false));

        Assert.False(_model.Find("fields")!.Properties["enabled"]!.GetValue<bool>());
    }

    [Fact]
    public void Select_Chosen_StoresTheOptionId()
    {
        RenderHosts();
        var cut = RenderField("fields", "tone");

        cut.On(".mud-select-input", each => each.MouseDown());
        Popovers.On(screen => screen.FindAll(".mud-list-item").Single(item => item.TextContent.Trim() == "Very formal").Click());

        Assert.Equal("veryFormal", Value("fields", "tone"));
    }

    [Fact]
    public void Credential_ListsTheWorkspacesCredentialsAndLinksToThem()
    {
        RenderHosts();
        var cut = RenderField("llm-chat", "credential");

        Assert.Equal("credentials", cut.Find("a[aria-label='Open the credentials for Connection']").GetAttribute("href"));
        cut.On(".mud-select-input", each => each.MouseDown());
        Assert.Equal(["Echo", "Local Ollama"], Popovers.FindAll(".mud-list-item").Select(item => item.TextContent.Trim()));
        Popovers.On(screen => screen.FindAll(".mud-list-item")[1].Click());
        Assert.Equal("Local Ollama", Value("llm-chat", "credential"));
    }

    [Fact]
    public void Credential_UnknownName_StaysListedAndNoneSaysWhereToAdd()
    {
        RenderHosts();
        _model.SetProperty("llm-chat", "credential", JsonValue.Create("Imported"));
        var cut = RenderField("llm-chat", "credential");
        cut.On(".mud-select-input", each => each.MouseDown());
        Assert.Contains("Imported", Popovers.FindAll(".mud-list-item").Select(item => item.TextContent.Trim()));

        _session.SetResources([], [], WorkspaceNames.Of([], [], []));
        cut = RenderField("llm-chat", "credential");
        Assert.Contains("No credentials yet", cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Store_ListsStoreReferences()
    {
        RenderHosts();
        var cut = RenderField("fields", "store");
        Assert.Contains("The path inside the store goes in its own field.", cut.Markup, StringComparison.Ordinal);

        cut.On(".mud-select-input", each => each.MouseDown());
        // MudSelect opens its list and sets the value after Click returns, so both are waited for (Iteration 4 close).
        Popovers.WaitForAssertion(() => Assert.Contains("$store:Docs", Popovers.FindAll(".mud-list-item").Select(item => item.TextContent.Trim())));
        Popovers.On(screen => screen.FindAll(".mud-list-item").Single(item => item.TextContent.Trim() == "$store:Docs").Click());

        cut.WaitForAssertion(() => Assert.Equal("$store:Docs", Value("fields", "store")));
    }

    [Fact]
    public void Store_ChosenStoreWithAnIndex_ShowsItsStatusAndAsksOnce()
    {
        var store = Api.AddDocumentStore("Docs");
        Api.SearchIndex = new SearchIndexDto("Echo", "hash", new DateTime(2026, 12, 15, 9, 0, 0, DateTimeKind.Utc), 3, 4);
        _session.SetStores([store]);
        _model.SetProperty("fields", "store", "$store:Docs");

        var cut = RenderField("fields", "store");
        cut.WaitForAssertion(() => Assert.Contains("Search index: 3 files, 4 passages, built ", cut.Markup, StringComparison.Ordinal));
        var again = RenderField("fields", "store");
        again.WaitForAssertion(() => Assert.Contains("Search index: 3 files", again.Markup, StringComparison.Ordinal));

        Assert.Single(Api.Calls, call => call == $"GetSearchIndex {store.Id}");
    }

    [Fact]
    public void Store_IndexUnreadable_ShowsTheUsualHint()
    {
        var store = Api.AddDocumentStore("Docs");
        Api.FailWith(nameof(INeuRailApi.GetSearchIndexAsync), new ApiException("The server answered 500.", 500));
        _session.SetStores([store]);
        _model.SetProperty("fields", "store", "$store:Docs");

        var cut = RenderField("fields", "store");

        cut.WaitForAssertion(() => Assert.Contains("The path inside the store goes in its own field.", cut.Markup, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(null, null, 0, 0, "No search index yet: build one on the Document Stores page to chat with this store.")]
    [InlineData("Echo", null, 0, 0, "The search index isn't built yet: build it on the Document Stores page.")]
    [InlineData("Echo", "2026-12-15T09:00:00Z", 1, 1, "Search index: 1 file, 1 passage, built ")]
    [InlineData("Echo", "2026-12-15T09:00:00Z", 1200, 3400, "Search index: 1,200 files, 3,400 passages, built ")]
    public void Store_IndexStatus_SaysWhatTheIndexHolds(string? credential, string? indexedAt, int files, int chunks, string expected)
    {
        DateTime? when = indexedAt is null ? null : DateTime.Parse(indexedAt, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal);

        Assert.StartsWith(expected, StorePropertyEditor.IndexStatus(new SearchIndexDto(credential, "hash", when, files, chunks)), StringComparison.Ordinal);
    }

    [Fact]
    public void Store_NoneOrUnknown_SaysWhereToAddAndKeepsTheName()
    {
        RenderHosts();
        _session.SetResources([], [], WorkspaceNames.Of([], [], []));
        Assert.Contains("No document stores yet", RenderField("fields", "store").Markup, StringComparison.Ordinal);
        _model.SetProperty("fields", "store", JsonValue.Create("$store:Gone"));
        var cut = RenderField("fields", "store");

        Assert.Contains("refers to the document store Gone, which doesn't exist", cut.Markup, StringComparison.Ordinal);
        cut.On(".mud-select-input", each => each.MouseDown());
        Assert.Equal(["$store:Gone"], Popovers.FindAll(".mud-list-item").Select(item => item.TextContent.Trim()));
    }

    [Fact]
    public void File_Chosen_StoresItsIdAndName()
    {
        RenderHosts();
        var cut = RenderField("document-loader", "file");

        cut.On(".mud-select-input", each => each.MouseDown());
        Popovers.On(screen => screen.FindAll(".mud-list-item").Single(item => item.TextContent.Trim() == "sample.md").Click());

        var file = _model.Find("document-loader")!.Properties["file"]!;
        Assert.Equal((_file.Id.ToString(), "sample.md"), (file["id"]!.GetValue<string>(), file["name"]!.GetValue<string>()));
        Assert.Contains("sample.md", cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void File_NoFiles_SaysWhereToUploadAndShowsAnImportedName()
    {
        _session.SetResources([], [], WorkspaceNames.Of([], [], []));
        _model.SetProperty("document-loader", "file", new JsonObject { ["id"] = Guid.NewGuid().ToString(), ["name"] = "old.md" });

        var cut = RenderField("document-loader", "file");

        Assert.Contains("No files yet", cut.Markup, StringComparison.Ordinal);
        Assert.Contains("old.md", cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void KeyValue_AddSetAndRemoveRows()
    {
        var cut = RenderField("prompt-template", "variables");

        cut.On("button.mud-button-root:not([aria-label])", each => each.Click());
        cut.On("input[aria-label='Variables: name 1']", each => each.Change("who"));
        cut.On("input[aria-label='Variables: value 1']", each => each.Change("$api:OpenAIKey"));
        Assert.Equal("$api:OpenAIKey", _model.Find("prompt-template")!.Properties["variables"]!["who"]!.GetValue<string>());
        Assert.Contains("can't hold an API key", cut.Markup, StringComparison.Ordinal);

        cut.On("button[aria-label='Remove who']", each => each.Click());
        Assert.False(_model.Find("prompt-template")!.IsSet("variables"));
    }

    [Fact]
    public void KeyValue_RowWithoutAName_IsntSaved()
    {
        var cut = RenderField("prompt-template", "variables");

        cut.On("button.mud-button-root:not([aria-label])", each => each.Click());
        cut.On("input[aria-label='Variables: value 1']", each => each.Change("orphan"));

        Assert.False(_model.Find("prompt-template")!.IsSet("variables"));
    }

    [Fact]
    public void Expression_ShowsProblemsAsTypedAndInsertsVariables()
    {
        RenderHosts();
        var cut = RenderField("fields", "total");
        Assert.Contains("An expression: numbers", cut.Markup, StringComparison.Ordinal);

        cut.On("input", each => each.Input("round($api:OpenAIKey"));
        cut.WaitForAssertion(() => Assert.Contains("can't read API keys", cut.Markup, StringComparison.Ordinal), TimeSpan.FromSeconds(5));

        cut.WaitForAssertion(() => Assert.Equal("round($api:OpenAIKey", Value("fields", "total")), TimeSpan.FromSeconds(5));
        _model.SetProperty("fields", "total", JsonValue.Create("2 *"));
        cut = RenderField("fields", "total");
        cut.On("button[aria-label='Insert a reference into Total']", each => each.Click());
        Assert.DoesNotContain("$api:", Popovers.Markup, StringComparison.Ordinal);
        ClickMenuItem("$var:Audience");

        cut.WaitForAssertion(() => Assert.Equal("2 * $var:Audience", Value("fields", "total")), TimeSpan.FromSeconds(5));
        cut.WaitForAssertion(() => Assert.Contains("Looks right.", cut.Markup, StringComparison.Ordinal), TimeSpan.FromSeconds(5));
    }

    private string? Value(string node, string property) => _model.Find(node)!.Properties[property]?.GetValue<string>();

    private IRenderedComponent<PropertyField> RenderField(string node, string property)
    {
        var widget = _model.Find(node)!;
        return Render<PropertyField>(parameters => parameters
            .Add(field => field.Node, widget)
            .Add(field => field.Property, widget.Descriptor!.Properties.Single(each => each.Id == property))
            .AddCascadingValue(_session));
    }

    [Fact]
    public void Field_ServerWarningOnTheProperty_ShowsTheWarningStateWithItsAdviceAndCode()
    {
        // R4.13: the server's issue keeps its property, and a field has a warning state beside its error state.
        _session.SetCheck(new CheckResultDto(
            [
                new CheckIssueDto("fields", NeuRail.Core.Validation.ValidationIssue.Warning(NeuRail.Core.Validation.IssueCodes.SecretInProperty, "Path holds what looks like a secret.", "Use an API key.")) { Property = "path" },
                new CheckIssueDto("fields", NeuRail.Core.Validation.ValidationIssue.Info(NeuRail.Core.Validation.IssueCodes.QuerySelectStar, "Name the columns.")) { Property = "path" },
                new CheckIssueDto("fields", NeuRail.Core.Validation.ValidationIssue.Warning(NeuRail.Core.Validation.IssueCodes.SecretInProperty, "Another field's.")) { Property = "authorization" },
            ],
            new CostEstimateDto(0, 0, 0, 0, null),
            []));

        var cut = RenderField("fields", "path");

        Assert.Contains("has-warning", cut.Find(".field").ClassName, StringComparison.Ordinal);
        Assert.Equal("Path holds what looks like a secret. Use an API key. (FCH3011)", cut.Find(".field-note.warning span").TextContent);
        Assert.Equal("Name the columns. (FCH7502)", cut.Find(".field-note.info span").TextContent);
        Assert.DoesNotContain("Another field's.", cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Field_ServerErrorOnTheProperty_ShowsInTheEditorsErrorLine()
    {
        _model.SetProperty("llm-chat", "model", JsonValue.Create("echo"));
        _session.SetCheck(new CheckResultDto(
            [new CheckIssueDto("llm-chat", NeuRail.Core.Validation.ValidationIssue.Error(NeuRail.Core.Validation.IssueCodes.InvalidPropertyValue, "Set an assistant or a connection, not both.", "Clear one of them.")) { Property = "model" }],
            new CostEstimateDto(0, 0, 0, 0, null),
            []));

        var cut = RenderField("llm-chat", "model");

        Assert.Contains("has-error", cut.Find(".field").ClassName, StringComparison.Ordinal);
        Assert.Contains("Set an assistant or a connection, not both. Clear one of them. (FCH3003)", cut.Markup, StringComparison.Ordinal);
    }
}
