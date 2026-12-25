using Bunit;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using NeuRail.Web.Client.Components;
using NeuRail.Web.Client.Tests.TestDoubles;

namespace NeuRail.Web.Client.Tests.Components;

/// <summary>The import dialog asks why when the server does (R7.14, DEC-147).</summary>
public sealed class OntologyImportDialogTests : ClientTestContext
{
    [Fact]
    public void Import_TheServerAsksWhy_ShowsTheFieldAndSendsTheAnswer()
    {
        Api.AsksWhyOnImport = "Say why Person.contact may be shown.";
        var dialogs = RenderHosts();
        dialogs.InvokeAsync(() => _ = OntologyImportDialog.ShowAsync(Services.GetRequiredService<IDialogService>()));
        dialogs.WaitForElement("#ontology-import");
        dialogs.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("name: People\n", "people.yaml"));
        dialogs.WaitForElement("#ontology-import-name");
        Assert.Empty(dialogs.FindAll("#ontology-import-reason"));

        dialogs.On("#ontology-import", button => button.Click());

        dialogs.WaitForAssertion(() => Assert.Contains("Say why Person.contact may be shown.", dialogs.Markup, StringComparison.Ordinal));
        dialogs.On("#ontology-import-reason", field => field.Input("Made-up people "));
        dialogs.On("#ontology-import", button => button.Click());

        dialogs.WaitForAssertion(() => Assert.Equal("Made-up people", Api.ImportReason));
    }
}
